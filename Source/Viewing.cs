using System;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// One watch of a strat, until it's stopped or restarted: the only code that pauses, resumes or steps CelesteTAS.
public sealed class Viewing
{
    public static readonly string[] SpeedNames = { "1x", "1/2x", "1/4x", "1/8x" };
    const int FramesToSettle = 10;

    /// The author's `# @Speed`s and `# @Pause`s play, until the viewer takes over.
    public bool AuthorTiming { get; private set; } = true;
    /// The viewer's speed, in SpeedNames.
    public int SpeedIndex { get; private set; }
    public bool Playing { get; private set; } = true;
    public int? SeekingTo { get; private set; }
    /// The `# @Pause` holding playback now.
    public Pause? Pausing { get; private set; }
    public float PauseProgress => Math.Min(1f, (float)pauseElapsed / pauseTotal);
    /// Waiting on the level's first frame until the game has caught up with loading it.
    public bool Settling { get; private set; }

    /// Slower than 1x: CelesteTAS stays paused and is stepped.
    bool Pacing => !AuthorTiming && Playing && SpeedIndex > 0 && SeekingTo == null;

    bool started, settles, pausedToSettle, playAfterSeek;
    int paceCount, drawn, pauseElapsed, pauseTotal = 1;
    int? pauseDone;

    public Viewing(bool settle) => settles = settle;

    /// Once a frame, before the controls. False when the run is over.
    public bool Underway()
    {
        if (!started) TasBridge.Play(StratJournalManager.PlaybackPath);
        started = true;
        if (SeekingTo is int target) Arrive(target);
        else if (Pausing == null && !Pacing && !Settling) Playing = TasBridge.Playing;
        return TasBridge.Running;
    }

    /// Once a frame, after the controls.
    public void Go()
    {
        if (Settling) KeepSettling();
        else if (Pacing && Pausing == null) Pace();
    }

    /// Once an update of the game: many a frame while fast-forwarding, none on some while playing slowly.
    public void Updated()
    {
        if (settles && Engine.Scene is Level) Settle();
        HoldPauses();
        if (OnLastFrame) TasBridge.Advance();
    }

    public void Drawn() => drawn++;

    // stepped onto, CelesteTAS doesn't show its message about pausing there
    static bool OnLastFrame => TasBridge.Playing && !TasBridge.FastForwarding && TasBridge.Played == TasBridge.TotalFrames - 1;

    // ---- what the viewer asks for ----------------------------------------------------

    public void PlayOrPause()
    {
        if (Playing) TakeOver();
        else Play();
    }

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
        if (AuthorTiming) Seek(TasBridge.Played, Playing);
        else if (Playing) PlayOn();
        return true;
    }

    public void ToggleAuthorTiming()
    {
        bool author = !AuthorTiming;
        if (author) SpeedIndex = 0;
        // a strat it can't seek in keeps its file, so only its `# @Pause`s follow
        if (!Seek(TasBridge.Played, Playing, author)) AuthorTiming = author;
    }

    /// Holds it while the viewer drags along the bar.
    public void Scrub()
    {
        if (Playing) Pause();
        AuthorTiming = false;
    }

    /// Pauses on a frame.
    public void SeekTo(int frame) => Seek(frame, play: false);

    /// The frame on screen again, from a variation's scan. False when it can't.
    public bool Refresh(TasScan scan) => Seek(scan, TasBridge.Played, Playing && TasBridge.Played < scan.TotalFrames, AuthorTiming);

    // ---- playing and seeking ---------------------------------------------------------

    void Play()
    {
        bool atTheEnd = TasBridge.Played >= TasBridge.TotalFrames;
        if (atTheEnd && StratJournalManager.CanSeek) Seek(StratJournalManager.StartFrame, play: true, AuthorTiming);
        else PlayOn();
    }

    void PlayOn()
    {
        Playing = true;
        paceCount = 0;
        if (!Pacing) TasBridge.Resume();
    }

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
        const int firstCelesteTasCanStopAt = 1;
        frame = Math.Clamp(frame, firstCelesteTasCanStopAt, scan.TotalFrames);
        if (!StratJournalManager.PlayTo(scan, frame, author)) return false;
        (SeekingTo, playAfterSeek, Playing, AuthorTiming) = (frame, play, false, author);
        return true;
    }

    void Arrive(int target)
    {
        if (!TasBridge.Paused) return;
        SeekingTo = null;
        pauseDone = target;
        if (TasBridge.Played != target) Logger.Warn(StratJournalManager.Tag, $"seek to frame {target} stopped at {TasBridge.Played}");
        else if (playAfterSeek) Play();
    }

    void Pace()
    {
        if (TasBridge.Played >= TasBridge.TotalFrames) { Playing = false; return; }
        paceCount++;
        if (!TasBridge.Paused) TasBridge.Pause();
        else if (paceCount >= 1 << SpeedIndex)
        {
            paceCount = 0;
            TasBridge.Advance();
        }
    }

    void Settle()
    {
        (settles, Settling, Playing, drawn) = (false, true, true, 0);
        TasBridge.Pause();
    }

    void KeepSettling()
    {
        pausedToSettle |= TasBridge.Paused;
        bool takenOver = !Playing || SeekingTo != null || pausedToSettle && !TasBridge.Paused;
        if (!takenOver && drawn < FramesToSettle) return;
        Settling = false;
        if (!takenOver) PlayOn();
    }

    // ---- timed pauses ----------------------------------------------------------------

    void HoldPauses()
    {
        var timeline = StratJournalManager.Timeline;
        bool showing = AuthorTiming && StratJournalModule.Settings.Annotations && timeline.HasAnnotationLines
            && TasBridge.Running && !TasBridge.FastForwarding;
        int next = TasBridge.Played;
        if (Pausing is Pause pause)
        {
            bool held = showing && next == pause.Frame && TasBridge.Paused;
            if (held && ++pauseElapsed < pauseTotal) return;
            if (held) TasBridge.Resume();
            pauseDone = pause.Frame;
            Pausing = null;
            return;
        }
        if (next < pauseDone || !TasBridge.Running) pauseDone = null;
        if (!showing || TasBridge.Paused || next == pauseDone || timeline.PauseAt(next) is not Pause at) return;
        TasBridge.Pause();
        (Pausing, pauseElapsed, pauseTotal) = (at, 0, Math.Max(1, (int)MathF.Round(at.Seconds * 60f)));
    }
}
