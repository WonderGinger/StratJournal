using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The viewer's controls while the journal plays a strat (never for a TAS run from Studio): play
/// and pause, a frame either way, slower speeds, restart, stop, and seeking on the bar.
/// - From the start, the strat plays at its author's `# @Speed`s and stops at their `# @Pause`s.
///   Pausing, stepping, seeking or picking a speed hands it to the viewer (ViewerMode), without
///   either, until Restart.
/// - A watch begun in the overworld from the start settles on the level's first frame until the
///   game runs steadily (a Watch From's seek fast-forwards through the load).
/// - Seeking writes the playback file again and plays it to the frame (PlaybackFile, Seeking).
/// - Slower speeds keep CelesteTAS paused and advance a frame every 2nd, 4th or 8th update, as its
///   own fast-forward does while paused; 1x is plain running.
public static class PlaybackControls
{
    public static readonly string[] SpeedNames = { "1x", "1/2x", "1/4x", "1/8x" };
    // updates the bar stays up after the last input, while playing
    const int ShowFor = 120;
    // updates after the last step back before seeking, so held steps seek once
    const int StepBackWait = 12;
    // a seek that hasn't arrived by then has failed
    const int SeekTimeout = 60 * 20;
    // after a load from the overworld: steady updates in a row before it plays on, and the most
    // updates to wait
    const int SettleFor = 10, SettleMax = 60 * 10;
    // a steady update comes this long after the last: a frame drawn between (catch-up updates come
    // together), and no slow frame
    const long DrawnGapMs = 8, SteadyGapMs = 34;

    public static int SpeedIndex { get; private set; }
    /// The viewer has taken over from the author's speeds.
    public static bool ViewerMode { get; private set; }
    /// The viewer wants it playing (at 1x CelesteTAS runs; slower, it's paced here).
    public static bool Playing { get; private set; }
    /// The frame a seek is on its way to, or null.
    public static int? SeekingTo { get; private set; }
    public static int StepBackPending { get; private set; }
    /// Dragging along the bar, and the frame under the mouse.
    public static bool Dragging { get; private set; }
    public static int DragFrame { get; private set; }
    /// Updates since the viewer last did anything.
    public static int Idle { get; private set; }
    /// Where the bar's track is, in the HUD, set by the bar as it draws.
    public static Rectangle Track { get; set; }
    /// Where the bar's author-timing toggle is (on while !ViewerMode), set by the bar.
    public static Rectangle Toggle { get; set; }

    /// Paused on the level's first frame until the game runs steadily, after a watch began in the
    /// overworld.
    public static bool Settling { get; private set; }

    public static bool Pacing => ViewerMode && Playing && SpeedIndex > 0 && SeekingTo == null;
    public static bool BarShown => Dragging || SeekingTo != null || !Playing || Idle < ShowFor;

    static KeyRepeat stepForward, stepBack;
    static int paceCount, backWait, seekUpdates, parsesAtSeek;
    static int steady, settleUpdates;
    static bool playAfterSeek, mouseSaved, mouseWasVisible, settleOnArrival, settleSeen;
    static readonly Stopwatch seekClock = new(), updateClock = new();

    /// A watch began: from the start (the author's speeds), or seeking to a section, then playing.
    /// `settle`: it began in the overworld from the start, so it waits on the level's first frame
    /// until the game catches up with the load.
    public static void Began(int? seekTo, bool author, bool settle)
    {
        if (!mouseSaved) (mouseSaved, mouseWasVisible) = (true, Engine.Instance.IsMouseVisible);
        (SpeedIndex, ViewerMode, Playing, StepBackPending, Dragging, Idle) = (0, !author, true, 0, false, 0);
        (settleOnArrival, Settling) = (settle && seekTo == null, false);
        SeekingTo = null;
        if (seekTo is int frame) Arriving(frame, play: true, author);
    }

    /// The toggle: the author's timing back from this frame (playing or paused as it was), or the
    /// viewer taking over without it.
    static void ToggleAuthorTiming()
    {
        Audio.Play(ViewerMode ? SFX.ui_main_button_toggle_on : SFX.ui_main_button_toggle_off);
        bool author = ViewerMode;
        if (author) SpeedIndex = 0;
        Seek(TasBridge.Played, Playing, author);
        // a strat the journal can't seek in keeps its file: only its `# @Pause`s follow the toggle
        if (SeekingTo == null) ViewerMode = !author;
    }

    public static void Ended()
    {
        (ViewerMode, Playing, StepBackPending, Dragging, settleOnArrival, Settling) = (false, false, 0, false, false, false);
        SeekingTo = null;
        if (mouseSaved) Engine.Instance.IsMouseVisible = mouseWasVisible;
        mouseSaved = false;
    }

    /// Once a game update while watching.
    public static void Update()
    {
        if (!TasBridge.Running && SeekingTo == null || TasBridge.PlayPending) return;
        GhostFrames.Record();
        // the mouse picks frames on the bar
        Engine.Instance.IsMouseVisible = true;
        Idle++;
        if (RealInput.Changed || RealInput.MouseMoved) Idle = 0;

        var settings = StratJournalModule.Settings;
        // Play From Here's combo goes before Stop and Restart, as it may have their button in it; as
        // a single key it goes after them, so a key they share stays theirs
        if (SeekingTo == null && RealInput.ComboPressed(settings.PlaybackPlayFromHere, atLeast: 2)) { StratJournalManager.PlayFromHere(); return; }
        // Stop and Restart work while a seek is on its way too
        if (RealInput.Pressed(settings.PlaybackStop) || RealInput.KeyPressed(Keys.Escape)) { StratJournalManager.StopWatching(); return; }
        if (RealInput.Pressed(settings.PlaybackRestart)) { StratJournalManager.Watch(StratJournalManager.Watching); return; }
        if (SeekingTo == null && RealInput.ComboPressed(settings.PlaybackPlayFromHere)) { StratJournalManager.PlayFromHere(); return; }

        if (SeekingTo is int target) { WaitForSeek(target); return; }
        if (settleOnArrival && Engine.Scene is Level) StartSettling();
        if (StratJournalManager.Pausing == null && !Pacing && !Settling) Playing = TasBridge.Playing;

        if (RealInput.Pressed(settings.PlaybackPlayPause)) { if (Playing) PauseByHand(); else Play(); }
        if (RealInput.Pressed(settings.PlaybackFaster)) SetSpeed(SpeedIndex - 1);
        if (RealInput.Pressed(settings.PlaybackSlower)) SetSpeed(SpeedIndex + 1);
        if (stepForward.Update(RealInput.Down(settings.PlaybackStepForward))) StepForward();
        if (stepBack.Update(RealInput.Down(settings.PlaybackStepBack)) && StratJournalManager.CanSeek)
        {
            Pause();
            StepBackPending++;
            backWait = 0;
        }
        if (StepBackPending > 0 && !stepBack.Held && ++backWait >= StepBackWait)
        {
            int to = Math.Max(0, TasBridge.Played - StepBackPending);
            StepBackPending = 0;
            Seek(to, play: false);
            return;
        }
        if (!VariationPicker.Update()) UpdateMouse();
        if (Settling) Settle();
        else Pace();
    }

    // the level's first frame is on screen: paused there, wanting to play, until the game runs
    // steadily (its first frames after a load are slow, and the TAS would play several per drawn
    // frame, sounds bunched together)
    static void StartSettling()
    {
        (settleOnArrival, Settling, settleSeen, Playing, steady, settleUpdates) = (false, true, false, true, 0, 0);
        TasBridge.Pause();
        updateClock.Restart();
    }

    static void Settle()
    {
        settleSeen |= TasBridge.Paused;
        // paused, stepped, sought or played on by the viewer: theirs from here
        if (!Playing || SeekingTo != null || (settleSeen && !TasBridge.Paused)) { Settling = false; return; }
        long gap = updateClock.ElapsedMilliseconds;
        updateClock.Restart();
        steady = gap >= DrawnGapMs && gap <= SteadyGapMs ? steady + 1 : 0;
        if (steady < SettleFor && ++settleUpdates < SettleMax) return;
        Settling = false;
        paceCount = 0;
        if (!Pacing) TasBridge.Resume();
    }

    static void Play()
    {
        // at the end, from where the strat proper starts
        if (TasBridge.Played >= TasBridge.TotalFrames && StratJournalManager.CanSeek) { PlayFrom(StratJournalManager.StartFrame); return; }
        Playing = true;
        paceCount = 0;
        if (!Pacing) TasBridge.Resume();
    }

    static void Pause()
    {
        Playing = false;
        TasBridge.Pause();
    }

    // the viewer stopped it: from here it's theirs, without the author's speeds and `# @Pause`s
    // (the same frame again, from a file without them)
    static void PauseByHand()
    {
        Pause();
        if (ViewerMode) return;
        Seek(TasBridge.Played, play: false);
        ViewerMode = true;
    }

    static void StepForward()
    {
        if (Playing || !ViewerMode) { PauseByHand(); return; }
        if (TasBridge.Played < TasBridge.TotalFrames) TasBridge.Advance();
    }

    static void SetSpeed(int index)
    {
        index = Math.Clamp(index, 0, SpeedNames.Length - 1);
        if (index == SpeedIndex && ViewerMode) return;
        SpeedIndex = index;
        Audio.Play(SFX.ui_main_roll_up);
        // the author's speeds end here: the same frame again, without them
        if (!ViewerMode) Seek(TasBridge.Played, Playing);
        else if (Playing) { paceCount = 0; if (!Pacing) TasBridge.Resume(); }
    }

    /// From a frame on, playing on with the author's timing or at the viewer's speed (play at the end).
    public static void PlayFrom(int frame) => Seek(frame, play: true, author: !ViewerMode);

    /// The frame on screen again from a variation's scan, playing or paused as it was (paused when
    /// that's the variation's end). False when it can't.
    public static bool Refresh(TasScan scan) =>
        Seek(scan, TasBridge.Played, Playing && TasBridge.Played < scan.TotalFrames, author: !ViewerMode);

    static void Seek(int frame, bool play, bool author = false) => Seek(StratJournalManager.PlayingScan, frame, play, author);

    static bool Seek(TasScan scan, int frame, bool play, bool author)
    {
        if (scan == null) return false;
        frame = Math.Clamp(frame, 0, scan.TotalFrames);
        if (!StratJournalManager.SeekTo(scan, frame, author)) return false;
        Arriving(frame, play, author);
        return true;
    }

    static void Arriving(int frame, bool play, bool author = false)
    {
        (SeekingTo, playAfterSeek, Playing, ViewerMode, seekUpdates, parsesAtSeek) = (frame, play, false, !author, 0, TasBridge.Parses);
        seekClock.Restart();
    }

    // CelesteTAS fast-forwards to the seek's breakpoint and pauses there
    static void WaitForSeek(int target)
    {
        seekUpdates++;
        // a strat with Read, Repeat or Play only seeks to a section's line, whose frame the journal
        // can't know: there, pausing at the breakpoint is arriving
        bool restarted = TasBridge.Parses > parsesAtSeek;
        // and not while CelesteTAS is still in the fast-forward's burst of updates: resuming there
        // would play the rest of the burst at fast-forward speed
        if (restarted && TasBridge.Running && TasBridge.Paused && TasBridge.PlaybackSpeed <= 1f
            && (TasBridge.Played == target || !StratJournalManager.CanSeek))
        {
            Logger.Info(StratJournalManager.Tag, $"seek to frame {target}: {seekClock.ElapsedMilliseconds} ms, {seekUpdates} updates");
            SeekingTo = null;
            StratJournalManager.SkipPauseAt(target);
            if (playAfterSeek) Play();
        }
        // paused past the target (it played through), or never there: the viewer has it back
        else if (restarted && TasBridge.Running && TasBridge.Paused && TasBridge.Played > target && StratJournalManager.CanSeek || seekUpdates > SeekTimeout)
        {
            Logger.Warn(StratJournalManager.Tag, $"seek to frame {target} didn't arrive (at {TasBridge.Played})");
            SeekingTo = null;
        }
    }

    // slower than 1x: paused, a frame every few updates
    static void Pace()
    {
        if (!Pacing || StratJournalManager.Pausing != null) return;
        if (TasBridge.Played >= TasBridge.TotalFrames) { Playing = false; return; }
        if (!TasBridge.Paused) { TasBridge.Pause(); return; }
        if (++paceCount % (1 << SpeedIndex) == 0) TasBridge.Advance();
    }

    static void UpdateMouse()
    {
        var at = RealInput.MousePosition;
        if (BarShown && !Dragging && RealInput.LeftPressed && Toggle.Contains((int)at.X, (int)at.Y)) { ToggleAuthorTiming(); return; }
        if (!Dragging && OverBar(at) && RealInput.LeftPressed && StratJournalManager.CanSeek)
        {
            Dragging = true;
            if (Playing) Pause();
            ViewerMode = true;
        }
        if (!Dragging) return;
        DragFrame = FrameAt(at.X);
        if (RealInput.LeftDown) return;
        Dragging = false;
        // scrubbing lands paused
        Seek(DragFrame, play: false);
    }

    /// Whether a point of the HUD is on the bar's track (or near enough to grab it).
    public static bool OverBar(Vector2 at)
    {
        var track = Track;
        return BarShown && track.Width > 0 && at.X >= track.Left - 10 && at.X <= track.Right + 10
            && at.Y >= track.Top - 24 && at.Y <= track.Bottom + 24;
    }

    /// The frame at a point along the bar's track.
    public static int FrameAt(float x)
    {
        var track = Track;
        if (track.Width <= 0) return 0;
        float along = Math.Clamp((x - track.Left) / track.Width, 0f, 1f);
        return (int)MathF.Round(along * TasBridge.TotalFrames);
    }
}
