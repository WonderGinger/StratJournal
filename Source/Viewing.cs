using System;
using Monocle;

namespace Celeste.Mod.StratJournal;

public sealed class Viewing
{
    public static readonly string[] SpeedNames = { "1x", "1/2x", "1/4x", "1/8x" };
    const int FramesToSettle = 10;

    public bool AuthorTiming { get; private set; } = true;
    public int SpeedIndex { get; private set; }
    public bool Playing { get; private set; } = true;
    public int? SeekingTo { get; private set; }
    public Pause? Pausing { get; private set; }
    public float PauseProgress => Math.Min(1f, (float)pauseElapsed / pauseTotal);
    public bool Settling { get; private set; }

    bool Pacing => !AuthorTiming && Playing && SpeedIndex > 0 && SeekingTo == null;

    bool started, willSettle, pausedToSettle, playAfterSeek;
    int paceCount, drawn, pauseElapsed, pauseTotal = 1;
    int? pauseDone;

    public Viewing(bool settle) => willSettle = settle;

    public bool BeforeControls()
    {
        if (!started) TasBridge.Play(StratWatch.PlaybackPath);
        started = true;
        if (SeekingTo is int target) Arrive(target);
        else if (Pausing == null && !Pacing && !Settling) Playing = TasBridge.Playing;
        return TasBridge.Running;
    }

    public void AfterControls()
    {
        if (Settling) KeepSettling();
        else if (Pacing && Pausing == null) Pace();
    }

    // many times a frame while fast-forwarding, and not on every frame in slow motion
    public void AfterUpdate()
    {
        if (willSettle && Engine.Scene is Level) Settle();
        HoldPauses();
        if (WouldShowPauseMessage) TasBridge.Advance();
    }

    public void Drawn() => drawn++;

    static bool WouldShowPauseMessage => TasBridge.Playing && !TasBridge.FastForwarding && TasBridge.Played == TasBridge.TotalFrames - 1;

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

    public void Scrub()
    {
        if (Playing) Pause();
        AuthorTiming = false;
    }

    public void SeekTo(int frame) => Seek(frame, play: false);

    public bool Refresh(TasScan scan) => Seek(scan, TasBridge.Played, Playing && TasBridge.Played < scan.TotalFrames, AuthorTiming);

    void Play()
    {
        bool atTheEnd = TasBridge.Played >= TasBridge.TotalFrames;
        if (atTheEnd && StratWatch.CanSeek) Seek(StratWatch.StartFrame, play: true, AuthorTiming);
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

    bool Seek(int frame, bool play, bool author = false) => Seek(StratWatch.PlayingScan, frame, play, author);

    bool Seek(TasScan scan, int frame, bool play, bool author)
    {
        if (scan == null) return false;
        const int firstCelesteTasCanStopAt = 1;
        frame = Math.Clamp(frame, firstCelesteTasCanStopAt, scan.TotalFrames);
        if (!StratWatch.PlayTo(scan, frame, author)) return false;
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
        (willSettle, Settling, Playing, drawn) = (false, true, true, 0);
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

    void HoldPauses()
    {
        var timeline = TasAnnotations.Timeline;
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
