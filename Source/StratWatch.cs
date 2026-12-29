using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Monocle;

namespace Celeste.Mod.StratJournal;

public static class StratWatch
{
    public static string PlaybackPath => Path.Combine(Everest.PathSettings, "StratJournal", "playback.tas");

    public static JournalEntry Watching { get; private set; }
    public static Viewing Viewing { get; private set; }
    public static bool HasAuthorTiming { get; private set; }

    // kept after a watch, as Studio may play the file again
    public static PlaybackFile Playback { get; private set; }
    public static TasScan PlayingScan => Playback?.Scan;
    public static bool CanSeek => Playback != null && Seeking.CanSeek(PlayingScan);
    public static int StartFrame => PlayingScan?.SaveStateFrame ?? Math.Max(0, GhostFrames.FirstInControl);

    public static int? Variation { get; private set; }
    public static FrameCheckerRun Variations { get; private set; }

    static string fileBefore;
    static Action<Level> afterStop;

    static void Say(string message) => StratJournalModule.PopupMessage(message);

    public static bool Watch(JournalEntry entry, Action<Level> then = null)
    {
        if (!TasBridge.Works) return false;
        if (!File.Exists(entry.Path)) { Say($"{entry.Path}: file missing"); return false; }
        if (!entry.LoadsLevel) { Say($"{entry.Path}: missing a console load line"); return false; }
        TasScan scan;
        try { scan = TasScan.Read(entry.Path, File.ReadAllText(entry.Path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Couldn't read {entry.Path}: {e.Message}"); return false; }

        bool again = Watching == entry;
        var varied = again && Variation is int trial ? Varied(entry.Path, scan, trial) : null;
        if (!Write(PlaybackFile.FromStart(entry.Path, varied ?? scan, PlaybackPath))) return false;

        // given back afterwards, or Studio's play key would keep playing the strat
        if (Watching == null && !JournalSources.SamePath(TasBridge.FilePath, PlaybackPath)) fileBefore = TasBridge.FilePath;
        Watching = entry;
        Variation = varied != null ? Variation : null;
        FindVariations();
        HasAuthorTiming = PlaybackFile.HasTiming(PlayingScan.Lines);
        GhostFrames.Begin(entry, Variation);
        Viewing = new Viewing(settle: Engine.Scene is Overworld);
        PlaybackControls.Began();
        if (again) return true;
        afterStop = then;
        TasAnnotations.ShowBoxesAgain();
        return true;
    }

    public static bool PlayTo(TasScan scan, int frame, bool authorSpeeds)
    {
        if (Watching == null || !Seeking.CanSeek(scan)) return false;
        if (!Write(PlaybackFile.ToFrame(Playback.Strat, scan, PlaybackPath, frame, authorSpeeds))) return false;
        TasBridge.Play(PlaybackPath);
        return true;
    }

    static bool Write(PlaybackFile file)
    {
        try { SafeFile.Write(PlaybackPath, string.Join(Environment.NewLine, file.Lines) + Environment.NewLine); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't write {PlaybackPath}: {e.Message}");
            return false;
        }
        Playback = file;
        return true;
    }

    public static void EachFrame()
    {
        if (Viewing == null) return;
        if (!Viewing.BeforeControls()) { StopWatching(); return; }
        if (PlaybackControls.Leaves()) { Viewing?.BeforeControls(); return; }
        if (Viewing.SeekingTo == null) PlaybackControls.Update();
        Viewing.AfterControls();
    }

    public static void AfterUpdate()
    {
        if (Viewing == null) return;
        GhostFrames.Record();
        Viewing.AfterUpdate();
    }

    public static void PlayFromHere()
    {
        if (Viewing is not { SeekingTo: null } || !TasBridge.Running
            || Engine.Scene is not Level { Paused: false } || SpeedrunToolImports.SaveState == null) return;
        bool wouldStayFrozen = SpeedrunTool.SpeedrunToolSettings.Instance is not { Enabled: true };
        if (wouldStayFrozen) { Say(Dialog.Clean(DialogIds.NotSavedHereId)); return; }
        StopWatching();
        if (!SpeedrunToolImports.SaveState()) Say(Dialog.Clean(DialogIds.NotSavedHereId));
    }

    public static void Stop()
    {
        if (Engine.Scene is not Level level) return;
        var leave = afterStop;
        StopWatching();
        leave?.Invoke(level);
    }

    public static void StopWatching()
    {
        if (Watching == null) return;
        TasBridge.Stop();
        (Watching, Viewing, Variation, Variations, afterStop) = (null, null, null, null, null);
        PlaybackControls.Ended();
        if (fileBefore != null && JournalSources.SamePath(TasBridge.FilePath, PlaybackPath)) TasBridge.FilePath = fileBefore;
        fileBefore = null;
    }

    public static void FindVariations()
    {
        var fit = Watching == null ? default : TasAnnotations.ResultsOf(Playback.Strat).For(PlayingScan);
        Variations = fit.Durations != null ? fit.Run : null;
    }

    public static List<int> PlayingValues()
    {
        var lines = PlayingScan?.Lines ?? Array.Empty<string>();
        return FrameCheckerDurations.RangeLines(lines).Select(l => l > 0 ? FrameCheckerLines.Frames(lines[l - 1].Trim()) : 0).ToList();
    }

    public static bool Pick(int range, int value)
    {
        if (Watching == null || Variations is not { } run || !CanSeek) return false;
        var current = PlayingValues();
        if (range < current.Count && current[range] == value) return false;
        if (run.Pick(current, range, value) is not int trial || Varied(Playback.Strat, PlayingScan, trial) is not { } scan) return false;
        int same = PlayingScan.SameUntil(scan);
        if (!Viewing.Refresh(scan)) return false;
        Variation = trial;
        GhostFrames.Begin(Watching, trial, same);
        return true;
    }

    static TasScan Varied(string strat, TasScan scan, int trial)
    {
        var fit = TasAnnotations.ResultsOf(strat).For(scan);
        if (fit.Durations?.Trials.ContainsKey(trial) == true) return TasScan.Read(strat, string.Join("\n", fit.Durations.Apply(scan.Lines, trial)));
        Logger.Warn(StratJournalManager.Tag, $"{strat}: {fit.Problem ?? $"no trial {trial}"}");
        return null;
    }
}
