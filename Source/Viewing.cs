using System;
using System.Diagnostics;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// One watch of a strat, from its start until it's restarted or stopped: what plays next. The only
/// code that pauses, resumes or steps CelesteTAS, once a game update (Update) from what CelesteTAS
/// did and what the viewer asked for (PlaybackControls).
/// - From the start, the strat plays at its author's `# @Speed`s and stops at their `# @Pause`s
///   (AuthorTiming). Pausing, stepping, seeking or picking a speed hands it to the viewer, without
///   either, until they turn it back on or restart.
/// - A watch begun in the overworld settles on the level's first frame until the game runs steadily.
/// - Seeking writes the playback file again and plays it to the frame (PlaybackFile, Seeking).
/// - Slower speeds keep CelesteTAS paused and advance a frame every 2nd, 4th or 8th update, as its
///   own fast-forward does while paused; 1x is plain running.
public sealed class Viewing
{
    public static readonly string[] SpeedNames = { "1x", "1/2x", "1/4x", "1/8x" };
    // updates: a run that hasn't started by then won't, and a seek that hasn't arrived has failed
    const int StartTimeout = 600, SeekTimeout = 60 * 20;
    // after a load from the overworld: steady updates in a row before it plays on, and the most
    // updates to wait
    const int SettleFor = 10, SettleMax = 60 * 10;
    // a steady update comes this long after the last: a frame drawn between (catch-up updates come
    // together), and no slow frame
    const long DrawnGapMs = 8, SteadyGapMs = 34;

    /// The author's speeds and pauses play; off once the viewer has taken over.
    public bool AuthorTiming { get; private set; } = true;
    /// The viewer's speed, in SpeedNames.
    public int SpeedIndex { get; private set; }
    /// It's to play on (at 1x CelesteTAS runs; slower, it's stepped here).
    public bool Playing { get; private set; } = true;
    /// The frame a seek is on its way to, or null.
    public int? SeekingTo { get; private set; }
    /// The `# @Pause` holding playback now, or null, and how far through it is, 0 to 1.
    public Pause? Pausing { get; private set; }
    public float PauseProgress => pauseTotal == 0 ? 0 : Math.Min(1f, (float)pauseElapsed / pauseTotal);
    /// Paused on the level's first frame until the game runs steadily, after a watch began in the
    /// overworld.
    public bool Settling { get; private set; }

    bool Pacing => !AuthorTiming && Playing && SpeedIndex > 0 && SeekingTo == null;

    int paceCount, seekUpdates, parsesAtSeek, steady, settleUpdates, startUpdates;
    bool playAfterSeek, settleOnArrival, settleSeen, ran;
    readonly Stopwatch seekClock = new(), updateClock = new();
    int pauseElapsed, pauseTotal;
    bool pauseSeen;
    // the frame of the pause done in this pass, so resuming doesn't pause there again
    int pauseDone = -1;

    /// `settle`: it began in the overworld, so it waits on the level's first frame until the game
    /// catches up with the load.
    public Viewing(bool settle) => settleOnArrival = settle;

    /// Once a game update. `leaves` is asked first, and even while a seek is on its way: whether the
    /// viewer stopped, restarted or took over. `controls` is the rest of what they do, when it counts.
    /// False when the run is over.
    public bool Update(Func<bool> leaves, Action controls)
    {
        HoldPauses();
        if ((TasBridge.Running || SeekingTo != null) && !TasBridge.PlayPending && !leaves() && Underway())
        {
            controls();
            if (Settling) Settle();
            else Pace();
        }
        // another viewing's or nobody's from here; and a restart (or a seek) stops the run before it
        // starts the new one
        if (StratJournalManager.Viewing != this || TasBridge.PlayPending) return true;
        // the last frame as a frame advance: CelesteTAS pauses at the draft's end all the same, but
        // only toasts about it (how to stop it pausing) when it was running
        if (TasBridge.Playing && !TasBridge.FastForwarding && TasBridge.TotalFrames > 0 && TasBridge.Played == TasBridge.TotalFrames - 1)
            TasBridge.Advance();
        // CelesteTAS pauses at the end of a draft (as the playback file is), so a run that stops was
        // stopped, or never started
        ran |= TasBridge.Running;
        return TasBridge.Running || !ran && ++startUpdates <= StartTimeout;
    }

    // whether the viewer's controls count: not while a seek is on its way
    bool Underway()
    {
        if (SeekingTo is int target) { WaitForSeek(target); return false; }
        if (settleOnArrival && Engine.Scene is Level) StartSettling();
        if (Pausing == null && !Pacing && !Settling) Playing = TasBridge.Playing;
        return true;
    }

    // ---- what the viewer asks for ----------------------------------------------------

    public void PlayOrPause()
    {
        if (Playing) TakeOver();
        else Play();
    }

    /// Stops it on this frame.
    public void Pause()
    {
        Playing = false;
        TasBridge.Pause();
    }

    public void StepForward()
    {
        if (Playing || AuthorTiming) TakeOver();
        else if (TasBridge.Played < TasBridge.TotalFrames) TasBridge.Advance();
    }

    /// The next faster (-1) or slower (1) speed; false when there's none.
    public bool ChangeSpeed(int by)
    {
        int index = Math.Clamp(SpeedIndex + by, 0, SpeedNames.Length - 1);
        if (index == SpeedIndex && !AuthorTiming) return false;
        SpeedIndex = index;
        // the author's speeds end here: the same frame again, without them
        if (AuthorTiming) Seek(TasBridge.Played, Playing);
        else if (Playing) PlayOn();
        return true;
    }

    /// The author's timing back from this frame (playing or paused as it was), or the viewer taking
    /// over without it.
    public void ToggleAuthorTiming()
    {
        bool author = !AuthorTiming;
        if (author) SpeedIndex = 0;
        // a strat the journal can't seek in keeps its file: only its `# @Pause`s follow the toggle
        if (!Seek(TasBridge.Played, Playing, author)) AuthorTiming = author;
    }

    /// Holds it while the viewer drags along the bar; SeekTo ends that.
    public void Scrub()
    {
        if (Playing) Pause();
        AuthorTiming = false;
    }

    /// Pauses on a frame.
    public void SeekTo(int frame) => Seek(frame, play: false);

    /// The frame on screen again from a variation's scan, playing or paused as it was (paused when
    /// that's the variation's end). False when it can't.
    public bool Refresh(TasScan scan) => Seek(scan, TasBridge.Played, Playing && TasBridge.Played < scan.TotalFrames, AuthorTiming);

    // ---- playing and seeking ---------------------------------------------------------

    void Play()
    {
        // at the end, from where the strat proper starts
        if (TasBridge.Played >= TasBridge.TotalFrames && StratJournalManager.CanSeek) Seek(StratJournalManager.StartFrame, play: true, AuthorTiming);
        else PlayOn();
    }

    void PlayOn()
    {
        Playing = true;
        paceCount = 0;
        if (!Pacing) TasBridge.Resume();
    }

    // the viewer stopped it: from here it's theirs, without the author's speeds and `# @Pause`s
    // (the same frame again, from a file without them)
    void TakeOver()
    {
        Pause();
        if (!AuthorTiming) return;
        Seek(TasBridge.Played, play: false);
        AuthorTiming = false;
    }

    bool Seek(int frame, bool play, bool author = false) => Seek(StratJournalManager.PlayingScan, frame, play, author);

    bool Seek(TasScan scan, int frame, bool play, bool author)
    {
        if (scan == null) return false;
        // CelesteTAS can't stop before the first frame: it would play to the end
        frame = Math.Clamp(frame, 1, scan.TotalFrames);
        if (!StratJournalManager.PlayTo(scan, frame, author)) return false;
        (SeekingTo, playAfterSeek, Playing, AuthorTiming) = (frame, play, false, author);
        (seekUpdates, parsesAtSeek, startUpdates, ran) = (0, TasBridge.Parses, 0, false);
        seekClock.Restart();
        return true;
    }

    // CelesteTAS fast-forwards to the seek's breakpoint and pauses there
    void WaitForSeek(int target)
    {
        seekUpdates++;
        bool restarted = TasBridge.Parses > parsesAtSeek;
        // not while CelesteTAS is still in the fast-forward's burst of updates: resuming there
        // would play the rest of the burst at fast-forward speed
        if (restarted && TasBridge.Running && TasBridge.Paused && TasBridge.PlaybackSpeed <= 1f && TasBridge.Played == target)
        {
            Logger.Info(StratJournalManager.Tag, $"seek to frame {target}: {seekClock.ElapsedMilliseconds} ms, {seekUpdates} updates");
            SeekingTo = null;
            // arriving at a frame by a seek isn't playing into its pause
            pauseDone = target;
            if (playAfterSeek) Play();
        }
        // paused past the target (it played through), or never there: the viewer has it back
        else if (restarted && TasBridge.Running && TasBridge.Paused && TasBridge.Played > target || seekUpdates > SeekTimeout)
        {
            Logger.Warn(StratJournalManager.Tag, $"seek to frame {target} didn't arrive (at {TasBridge.Played})");
            SeekingTo = null;
        }
    }

    // slower than 1x: paused, a frame every few updates
    void Pace()
    {
        if (!Pacing || Pausing != null) return;
        if (TasBridge.Played >= TasBridge.TotalFrames) { Playing = false; return; }
        // the update the frame plays in counts too
        paceCount++;
        if (!TasBridge.Paused) { TasBridge.Pause(); return; }
        if (paceCount < 1 << SpeedIndex) return;
        paceCount = 0;
        TasBridge.Advance();
    }

    // ---- settling --------------------------------------------------------------------

    // the level's first frame is on screen: paused there, wanting to play, until the game runs
    // steadily (its first frames after a load are slow, and the TAS would play several per drawn
    // frame, sounds bunched together)
    void StartSettling()
    {
        (settleOnArrival, Settling, Playing) = (false, true, true);
        TasBridge.Pause();
        updateClock.Restart();
    }

    void Settle()
    {
        settleSeen |= TasBridge.Paused;
        // paused, stepped, sought or played on by the viewer: theirs from here
        if (!Playing || SeekingTo != null || (settleSeen && !TasBridge.Paused)) { Settling = false; return; }
        long gap = updateClock.ElapsedMilliseconds;
        updateClock.Restart();
        steady = gap >= DrawnGapMs && gap <= SteadyGapMs ? steady + 1 : 0;
        if (steady < SettleFor && ++settleUpdates < SettleMax) return;
        Settling = false;
        PlayOn();
    }

    // ---- timed pauses ----------------------------------------------------------------

    // per TAS frame while it plays, per real frame while it's paused
    void HoldPauses()
    {
        var timeline = StratJournalManager.Timeline;
        bool showing = AuthorTiming && StratJournalModule.Settings.Annotations && timeline.HasAnnotationLines
            && TasBridge.Running && !TasBridge.FastForwarding;
        int next = TasBridge.Frame + 1;
        if (Pausing is Pause pause)
        {
            pauseSeen |= TasBridge.Paused;
            // stepped, restarted, stopped or resumed by hand: the player has it
            if (!showing || next != pause.Frame || (pauseSeen && !TasBridge.Paused)) EndPause(pause);
            else if (++pauseElapsed >= pauseTotal) { TasBridge.Resume(); EndPause(pause); }
            return;
        }
        if (next < pauseDone || !TasBridge.Running) pauseDone = -1;
        if (!showing || TasBridge.Paused || next == pauseDone || timeline.PauseAt(next) is not Pause at) return;
        TasBridge.Pause();
        (Pausing, pauseElapsed, pauseTotal, pauseSeen) = (at, 0, Math.Max(1, (int)MathF.Round(at.Seconds * 60f)), false);
    }

    void EndPause(Pause pause)
    {
        pauseDone = pause.Frame;
        Pausing = null;
    }
}
