using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Monocle;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

/// The journal: its strats, watching one through CelesteTAS, and the annotations of whatever TAS
/// CelesteTAS plays, whether started here or from Studio.
public static class StratJournalManager
{
    public const string Tag = "StratJournal";
    const string PopupId = "StratJournal";
    const int StartTimeout = 600, ErrorsShown = 8;

    static StratJournalSettings Settings => StratJournalModule.Settings;

    /// The published strats: only a fetch writes here.
    public static string FetchedPath => Path.Combine(Everest.PathSettings, "StratJournal", "fetched");

    /// Author Mode is on and there are working copies to read (Settings.Folders).
    public static bool AuthorMode => Settings.AuthorMode && WorkingCopies.Count > 0;

    static List<string> WorkingCopies => Settings.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();

    /// The one file Watch plays (see PlaybackFile); Studio can keep it open.
    public static string PlaybackPath => Path.Combine(Everest.PathSettings, "StratJournal", "playback.tas");

    /// The strats people browse: those with a `# @Strat` line that can be watched here. The index
    /// holds drafts too. Mistakes are for the strat's author: the log, and Studio while it plays.
    public static List<JournalEntry> Entries { get; private set; } = new();
    /// The annotations of CelesteTAS's current file, rebuilt after each of its parses.
    public static AnnotationTimeline Timeline { get; private set; } = AnnotationTimeline.Empty;
    /// The strat being watched, or null.
    public static JournalEntry Watching { get; private set; }

    // the playback file as last written, kept after watching: Studio may play it again
    static PlaybackFile playback;
    // CelesteTAS's file before watching, given back after: Studio sends its file only when it
    // connects or opens one, so its play key would keep playing the strat
    static string fileBefore;
    static bool sawRunning;
    static int startFrames;
    static string shownErrors;
    // where the viewer's Stop goes from the level (back to the book), or null to stay in it; and the
    // same once stopped, until there's a level to leave (it was still loading)
    static Action<Level> afterStop, leaving;
    // the last Frame Checker export read, by its path and stamp
    static (string Path, long Stamp, FrameCheckerRun Run) results;

    public static void Load()
    {
        JournalFetch.Recover(FetchedPath);
        On.Monocle.Engine.Update += OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread += AnnotationLayers.AddTo;
        // once the chapters are loaded: listing the strats looks theirs up
        Everest.Events.GameLoader.OnLoadThread += StratFetch.StartIfEmpty;
    }

    public static void Initialize()
    {
        typeof(TasApi).ModInterop();
        typeof(FrameCheckerImports).ModInterop();
        typeof(SpeedrunToolImports).ModInterop();
    }

    public static void Unload()
    {
        StopWatching();
        On.Monocle.Engine.Update -= OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread -= AnnotationLayers.AddTo;
        Everest.Events.GameLoader.OnLoadThread -= StratFetch.StartIfEmpty;
    }

    static void Say(string message) => StratJournalModule.PopupMessage(message);
    static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    // ---- the journal -----------------------------------------------------------------

    /// The index of every strat (it's derived from the files, so it lives outside the journal
    /// folders). Other tools can read it.
    public static string IndexPath => Path.Combine(Everest.PathSettings, "StratJournal", "journal-index.json");

    /// Brings the index up to date with the published strats and, in Author Mode, the working
    /// copies: files that changed are read again and worked out in the game; the rest come from
    /// the index.
    public static void Reload()
    {
        // in Author Mode the working copies stand in for published strats at the same paths
        var working = AuthorMode ? WorkingCopies : new List<string>();
        var folders = new List<(string, string)>();
        foreach (string folder in working)
            folders.Add((folder, Path.GetFileName(folder.TrimEnd('\\', '/'))));
        folders.Add((FetchedPath, Path.GetFileName(FetchedPath)));

        var cached = JournalCache.Load(IndexPath, out string cacheError);
        if (cacheError != null) Logger.Warn(Tag, $"Rebuilding {IndexPath}: {cacheError}");
        var entries = JournalCache.Refresh(folders, cached, out bool changed, out var problems);
        foreach (string problem in problems) Logger.Warn(Tag, $"Couldn't read {problem}");

        foreach (var entry in entries)
        {
            // a file read anew: work it out, and say once what's wrong with it. A chapter that
            // wasn't found is looked up every time, as its map may be installed since
            bool known = entry.Resolved == ResolveVersion;
            if (known && (entry.Chapter != null || !entry.LoadsLevel)) continue;
            Resolve(entry);
            if (known && entry.Chapter == null) continue;
            changed = true;
            if (entry.ReadError != null) Logger.Warn(Tag, $"{entry.Path}: {entry.ReadError}");
            // a draft's mistakes are said when it plays
            if (!entry.Listed) continue;
            foreach (string error in entry.Errors) Logger.Warn(Tag, $"{entry.Path} {error}");
            if (!entry.Watchable) Logger.Warn(Tag, $"{entry.Path} isn't in the journal: it needs a console load of an installed chapter");
        }
        if (changed)
        {
            try { JournalCache.Save(IndexPath, entries); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logger.Warn(Tag, $"Couldn't write {IndexPath}: {e.Message}"); }
        }
        Entries = JournalSources.Shadow(entries, FetchedPath, working).Where(e => e.Listed && e.Watchable).ToList();
    }

    // ---- working out what the files don't say -------------------------------------------

    /// Raise when Resolve works something out differently, so indexed strats are done again.
    const int ResolveVersion = 4;
    // room → checkpoint per chapter side, only to tell which checkpoint the player is in
    static readonly Dictionary<(string Sid, int Side), Dictionary<string, string>> sectionsByChapter = new();

    /// The chapter as installed and a position start's room. Its checkpoint is `# @Checkpoint` as
    /// written: strats are checked before they're published.
    static void Resolve(JournalEntry entry)
    {
        entry.Resolved = ResolveVersion;
        (entry.AreaSid, entry.Chapter) = (null, null);
        if (Area(entry) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side]?.MapData is not MapData map) return;
        entry.AreaSid = area.SID;
        entry.Chapter = Dialog.Clean(area.Name);
        AddStartRoom(entry, map);
    }

    /// A chapter side's checkpoints in order, as (first room, name): its start, then the rest. The
    /// names are English in every language, as strats write them in `# @Checkpoint`.
    static List<(string Room, string Name)> Checkpoints(AreaData area, int side)
    {
        var mode = area.Mode[side];
        var english = Dialog.Languages.GetValueOrDefault("english");
        string Name(string key, string otherwise) => english != null && Dialog.Has(key, english) ? Dialog.Clean(key, english) : otherwise;
        var list = new List<(string, string)>();
        if (mode.MapData?.StartLevel()?.Name is string start) list.Add((start, Name("overworld_start", "Start")));
        foreach (var checkpoint in mode.Checkpoints ?? Array.Empty<CheckpointData>())
            list.Add((checkpoint.Level, Name(checkpoint.Name, checkpoint.Level)));
        return list;
    }

    /// Room → its checkpoint, for a chapter side, worked out once per game.
    static Dictionary<string, string> Sections(AreaData area, int side)
    {
        if (sectionsByChapter.TryGetValue((area.SID, side), out var sections)) return sections;
        var rooms = area.Mode[side].MapData.Levels
            .Select(l => new CheckpointMap.Room(l.Name, l.Bounds.X, l.Bounds.Y, l.Bounds.Width, l.Bounds.Height, CheckpointMap.Room.Rows(l.Solids)))
            .ToList();
        sections = CheckpointMap.Build(rooms, Checkpoints(area, side));
        sectionsByChapter[(area.SID, side)] = sections;
        return sections;
    }

    /// The chapter a strat's console load names, or null.
    public static AreaData Area(JournalEntry entry)
    {
        if (entry.Area == null) return null;
        if (!int.TryParse(entry.Area, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return AreaData.Get(entry.Area);
        return id < AreaData.Areas.Count ? AreaData.Areas[id] : null;
    }

    // a position start's room comes from the map
    static void AddStartRoom(JournalEntry entry, MapData map)
    {
        if (entry.StartX is not float x || entry.StartY is not float y) return;
        if (map.GetAt(new Vector2(x, y)) is LevelData level && !entry.Rooms.Contains(level.Name)) entry.Rooms.Insert(0, level.Name);
    }

    /// A strat's chapter side in the game's chapter order, or int.MaxValue when it isn't installed.
    public static int ChapterOrder(JournalEntry entry) =>
        entry.AreaSid != null && AreaData.Get(entry.AreaSid) is AreaData area ? area.ID * 3 + entry.Side : int.MaxValue;

    /// Where a strat's checkpoint comes in its chapter side, or
    /// int.MaxValue when it isn't one of them.
    public static int CheckpointOrder(JournalEntry entry)
    {
        if (entry.AreaSid == null || AreaData.Get(entry.AreaSid) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side] == null)
            return int.MaxValue;
        int index = Checkpoints(area, entry.Side).FindIndex(c => string.Equals(c.Name, entry.Checkpoint, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : int.MaxValue;
    }

    public static bool InRoom(JournalEntry entry, Session session) =>
        JournalSearch.InRoom(entry, session.Area.SID, (int)session.Area.Mode, session.Level);

    /// The checkpoint the session's room belongs to, by the map, or null.
    public static string CheckpointOf(Session session)
    {
        if (AreaData.Get(session.Area) is not AreaData area || area.Mode[(int)session.Area.Mode]?.MapData == null) return null;
        return Sections(area, (int)session.Area.Mode).TryGetValue(session.Level, out string section) ? section : null;
    }

    /// The chapter and side as JournalEntry.ChapterSide names them.
    public static string ChapterSide(Session session) =>
        $"{Dialog.Clean(AreaData.Get(session.Area).Name)} {"ABC"[Math.Clamp((int)session.Area.Mode, 0, 2)]}";

    // ---- watching --------------------------------------------------------------------

    /// Copies a strat into the playback file and plays it through CelesteTAS from its start, at the
    /// author's speeds. Its console load takes the game there, closing any menu. `then` leaves the
    /// level once the viewer stops watching (Stop); without it they stay there. False when it can't
    /// start (said in a popup).
    public static bool Watch(JournalEntry entry, Action<Level> then = null)
    {
        if (!TasBridge.Works) return false;
        if (!File.Exists(entry.Path)) { Say($"{entry.Path}: its file is gone"); return false; }
        if (!entry.LoadsLevel) { Say($"{entry.Path}: needs a console load line to watch from here"); return false; }
        TasScan scan;
        try { scan = TasScan.Read(entry.Path, File.ReadAllText(entry.Path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Couldn't read {entry.Path}: {e.Message}"); return false; }
        // Restart keeps the variation being watched
        bool again = Watching == entry;
        int? variation = again ? Variation : null;
        if (variation is int trial)
        {
            if (Varied(entry, scan.Lines, trial) is { } lines) scan = TasScan.Read(entry.Path, string.Join("\n", lines));
            else variation = null;
        }

        int saveLine = Seeking.CanSeek(scan) ? Seeking.SavePoint(scan).Line : 0;
        if (!WritePlayback(entry.Path, scan, PlaybackPlan.FromStart(saveLine))) return false;

        if (Watching == null && !SamePath(TasBridge.FilePath, PlaybackPath)) fileBefore = TasBridge.FilePath;
        (Watching, Variation) = (entry, variation);
        FindVariations();
        HasAuthorTiming = PlaybackFile.HasTiming(scan.Lines);
        GhostFrames.Begin(entry, variation);
        PlaybackControls.Began(settle: Engine.Scene is Overworld);
        // not on Restart: the viewer may have hidden Frame Checker's overlay
        if (!again) (imported, afterStop) = (default, then);
        leaving = null;
        Restart();
        return true;
    }

    /// Plays the strat being watched again, stopping after `played` frames (paused there), with the
    /// author's timing after it or at the viewer's speed, from the lines of `scan` (as they play, or
    /// a variation's). False when it can't (a strat with Read, Repeat or Play).
    public static bool SeekTo(TasScan scan, int played, bool author = false)
    {
        if (Watching == null || playback == null || !Seeking.CanSeek(scan)) return false;
        if (!WritePlayback(playback.Strat, scan, Seeking.Plan(scan, played, author))) return false;
        Restart();
        return true;
    }

    /// Where a play from the end starts: where the strat proper starts, the author's first
    /// `***S`, else the first frame Madeline was in control, else the start.
    public static int StartFrame => playback?.Scan.SaveStateFrame ?? Math.Max(0, GhostFrames.FirstInControl);

    public static bool CanSeek => playback != null && Seeking.CanSeek(playback.Scan);

    /// Whether the strat being watched has `# @Speed` or `# @Pause` lines (the bar's toggle).
    public static bool HasAuthorTiming { get; private set; }

    static bool WritePlayback(string strat, TasScan scan, PlaybackPlan plan)
    {
        try
        {
            var file = PlaybackFile.Build(strat, scan, PlaybackPath, plan);
            Directory.CreateDirectory(Path.GetDirectoryName(PlaybackPath)!);
            File.WriteAllLines(PlaybackPath + ".tmp", file.Lines);
            File.Move(PlaybackPath + ".tmp", PlaybackPath, true);
            playback = file;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't write {PlaybackPath}: {e.Message}");
            return false;
        }
    }

    // plays the playback file from its start (CelesteTAS loads a savestate on the way when it can)
    static void Restart()
    {
        sawRunning = false;
        startFrames = 0;
        TasBridge.Play(PlaybackPath);
    }

    /// Play from here: a SpeedrunTool savestate in the player's slot on the frame on screen, and
    /// Madeline theirs. CelesteTAS lets go and the state is saved in one step, before the level
    /// updates with the player's input; SpeedrunTool then holds the frame until they press
    /// something.
    public static void PlayFromHere()
    {
        if (Watching == null || PlaybackControls.SeekingTo != null || !TasBridge.Running
            || Engine.Scene is not Level { Paused: false } || SpeedrunToolImports.SaveState == null) return;
        // switched off, SpeedrunTool would save and never let go of the frame
        if (SpeedrunTool.SpeedrunToolSettings.Instance is not { Enabled: true }) { Say(Dialog.Clean(DialogIds.NotSavedHereId)); return; }
        TasBridge.StopThen(() =>
        {
            if (!SpeedrunToolImports.SaveState()) Say(Dialog.Clean(DialogIds.NotSavedHereId));
        });
        StopWatching(stopTas: false);
    }

    /// The viewer's Stop: ends the watch and goes back to where it began, before the level updates
    /// with their input.
    public static void Stop()
    {
        if (afterStop is not { } leave) { StopWatching(); return; }
        TasBridge.StopThen(() =>
        {
            if (Engine.Scene is Level level) leave(level);
            else leaving = leave;
        });
        StopWatching(stopTas: false);
    }

    public static void StopWatching(bool stopTas = true)
    {
        if (Watching == null) return;
        if (stopTas) TasBridge.Stop();
        Watching = null;
        Variation = null;
        Variations = null;
        afterStop = null;
        PlaybackControls.Ended();
        if (fileBefore != null) TasBridge.GiveBack(fileBefore, PlaybackPath);
        fileBefore = null;
    }

    static void OnEngineUpdate(On.Monocle.Engine.orig_Update orig, Engine self, GameTime gameTime)
    {
        orig(self, gameTime);
        if (TasBridge.TakeParsed()) RebuildTimeline();
        RealInput.Update();
        QuickMenu.Update();
        UpdatePause();
        if (leaving is { } leave && Engine.Scene is Level loaded) { leaving = null; leave(loaded); }
        if (Watching == null) return;
        PlaybackControls.Update();
        // a restart (Restart, a seek) stops the run before it starts the new one
        if (Watching == null || TasBridge.PlayPending) return;
        // the last frame as a frame advance: CelesteTAS pauses at the draft's end all the same, but
        // only toasts about it (how to stop it pausing) when it was running
        if (TasBridge.Playing && !TasBridge.FastForwarding && TasBridge.TotalFrames > 0 && TasBridge.Played == TasBridge.TotalFrames - 1)
            TasBridge.Advance();
        // CelesteTAS pauses at the end of a draft (as the playback file is), so a run that stops was
        // stopped, or never started
        if (TasBridge.Running) sawRunning = true;
        else if (sawRunning || ++startFrames > StartTimeout) StopWatching(stopTas: false);
    }

    // ---- timed pauses ----------------------------------------------------------------

    /// The `# @Pause` holding playback now, or null.
    public static Pause? Pausing { get; private set; }
    /// How far through the pause it is, 0 to 1.
    public static float PauseProgress => pauseTotal == 0 ? 0 : Math.Min(1f, (float)pauseElapsed / pauseTotal);
    static int pauseElapsed, pauseTotal;
    static bool pauseSeen;
    // the frame of the pause done in this pass, so resuming doesn't pause there again
    static int pauseDone = -1;

    // once per game update: per TAS frame while it plays, per real frame while it's paused
    static void UpdatePause()
    {
        // only a strat watched from the journal pauses, as only it plays its `# @Speed`s, and not
        // once the viewer has taken over (PlaybackControls.ViewerMode)
        bool showing = Settings.Annotations && Timeline.HasAnnotationLines && TasBridge.Running && !TasBridge.FastForwarding
            && Watching != null && !PlaybackControls.ViewerMode;
        // playing forward: running, or the viewer's slower speed (paused between frames)
        bool pacing = Watching != null && PlaybackControls.Pacing;
        int next = TasBridge.Frame + 1;
        if (Pausing is Pause pause)
        {
            pauseSeen |= TasBridge.Paused;
            // stepped, restarted, stopped or resumed by hand: the player has it
            if (!showing || next != pause.Frame || (pauseSeen && !TasBridge.Paused)) EndPause(pause);
            else if (++pauseElapsed >= pauseTotal) { if (!pacing) TasBridge.Resume(); EndPause(pause); }
            return;
        }
        if (next < pauseDone || !TasBridge.Running) pauseDone = -1;
        if (!showing || (TasBridge.Paused && !pacing) || next == pauseDone || Timeline.PauseAt(next) is not Pause at) return;
        TasBridge.Pause();
        (Pausing, pauseElapsed, pauseTotal, pauseSeen) = (at, 0, Math.Max(1, (int)MathF.Round(at.Seconds * 60f)), false);
    }

    static void EndPause(Pause pause)
    {
        pauseDone = pause.Frame;
        Pausing = null;
    }

    /// Arriving at a frame by a seek isn't playing into its pause.
    public static void SkipPauseAt(int frame) => pauseDone = frame;

    // ---- Frame Checker variations ------------------------------------------------------

    /// The Frame Checker trial watched in place of the strat as written, or null.
    public static int? Variation { get; private set; }

    /// The strat being watched, as it plays (a variation's frames, or as written); a new scan
    /// whenever its lines change.
    public static TasScan PlayingScan => playback?.Scan;

    /// The strat being watched's Frame Checker results, when it has its durations too: then each
    /// trial can be watched. Looked up when a watch starts and after each parse.
    public static FrameCheckerRun Variations { get; private set; }

    static void FindVariations() => Variations = Watching?.Durations != null ? ResultsFor(playback?.Strat) : null;

    /// The values the strat being watched plays on its `# range:` lines, in order.
    public static List<int> PlayingValues()
    {
        var lines = playback?.Scan.Lines ?? Array.Empty<string>();
        return FrameCheckerDurations.RangeLines(lines).Select(l => l > 0 ? FrameCheckerLines.Frames(lines[l - 1].Trim()) : 0).ToList();
    }

    /// Watches the trial with `value` on range `range` that keeps the most of the other ranges'
    /// values, playing the frame on screen again with it. False when it's already that value, no
    /// trial has it or the playback file can't be written: then what plays stays as it was.
    public static bool Pick(int range, int value)
    {
        if (Watching == null || Variations is not { } run || !CanSeek) return false;
        var current = PlayingValues();
        if (range < current.Count && current[range] == value) return false;
        if (run.Pick(current, range, value) is not int trial || Varied(Watching, playback.Scan.Lines, trial) is not { } lines) return false;
        var scan = TasScan.Read(playback.Strat, string.Join("\n", lines));
        int same = playback.Scan.SameUntil(scan);
        if (!PlaybackControls.Refresh(scan)) return false;
        Variation = trial;
        GhostFrames.Begin(Watching, trial, same);
        return true;
    }

    // a strat's lines played as one of its trials, or null when its durations no longer fit
    static string[] Varied(JournalEntry entry, string[] lines, int trial)
    {
        if (entry.Durations is not string path || ResultsFor(entry.Path) is not { } run) return null;
        try
        {
            var durations = FrameCheckerDurations.Parse(File.ReadAllText(path), out string error);
            string problem = error ?? durations.Mismatch(lines, run);
            if (problem == null && durations.Trials.ContainsKey(trial)) return durations.Apply(lines, trial);
            Logger.Warn(Tag, $"{path} doesn't fit: {problem ?? $"no trial {trial}"}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logger.Warn(Tag, $"can't read {path}: {e.Message}"); }
        return null;
    }

    // ---- annotations -----------------------------------------------------------------

    // after each parse of CelesteTAS's file (a file it couldn't parse has no inputs: an empty timeline)
    static void RebuildTimeline()
    {
        var parse = TasBridge.Parse();
        if (playback != null && string.Equals(TasBridge.FilePath, PlaybackPath, StringComparison.OrdinalIgnoreCase))
        {
            FindVariations();
            parse = playback.AsStrat(parse);
        }
        var timeline = parse.Frames == 0 ? AnnotationTimeline.Empty : AnnotationTimeline.Build(parse, ResultsFor);
        var errors = timeline.Errors;
        foreach (var error in errors) Logger.Warn(Tag, error.ToString());
        if (parse.Frames > 0) ImportIntoFrameChecker(TasBridge.FilePath);
        Timeline = timeline;
        ShowErrors(errors);
    }

    // the Frame Checker export beside a file (or the strat the playback file plays), whether or
    // not the journal is loaded: a strat run from Studio has it too
    static FrameCheckerRun ResultsFor(string file)
    {
        if (ExportBeside(file, out long stamp) is not string csv) return null;
        if (results.Path == csv && results.Stamp == stamp) return results.Run;
        FrameCheckerRun run = null;
        try { run = FrameCheckerRun.Parse(File.ReadAllText(csv), out _); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logger.Warn(Tag, $"can't read {csv}: {e.Message}"); }
        results = (csv, stamp, run);
        return run;
    }

    // the experiment.csv of the strat a file is (or the playback file plays), when its folder holds
    // only that strat; null otherwise
    static string ExportBeside(string file, out long stamp)
    {
        stamp = 0;
        string strat = string.Equals(file, PlaybackPath, StringComparison.OrdinalIgnoreCase) ? playback?.Strat : file;
        if (strat == null || (stamp = JournalIndex.ResultsStamp(strat)) == 0) return null;
        string folder = Path.GetDirectoryName(strat) ?? "";
        try { return Directory.GetFiles(folder, "*.tas").Length == 1 ? Path.Combine(folder, JournalIndex.ResultsFile) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // the export last given to Frame Checker, by its path and stamp
    static (string Path, long Stamp) imported;

    // Frame Checker draws the playing strat's export (its boxes, with its overlay on, or off when
    // the import fails): again only when the strat or its export changes, or a watch starts. Not
    // for the file in Frame Checker's own folder, whose export it wrote itself.
    static void ImportIntoFrameChecker(string file)
    {
        if (ExportBeside(file, out long stamp) is not string csv || imported == (csv, stamp) || FrameCheckerImports.ImportCSV == null) return;
        if (SamePath(Path.GetDirectoryName(csv), Path.Combine(Everest.PathGame, "FrameChecker"))) return;
        imported = (csv, stamp);
        bool worked = FrameCheckerImports.ImportCSV(Path.GetFullPath(csv));
        FrameCheckerImports.SetVisibility?.Invoke(worked);
        if (!worked) Logger.Warn(Tag, $"Frame Checker couldn't import {csv}");
    }

    // in Studio and the game, once each time the mistakes change
    static void ShowErrors(IReadOnlyList<AnnotationError> errors)
    {
        string text = errors.Count == 0 ? null : string.Join("\n", errors.Take(ErrorsShown).Select(e => e.ToString()))
            + (errors.Count > ErrorsShown ? $"\n...and {errors.Count - ErrorsShown} more in log.txt" : "");
        if (text == shownErrors) return;
        shownErrors = text;
        if (text == null) return;
        TasApi.ShowStudioPopupMessage?.Invoke(PopupId, "Annotation mistakes", text);
        Say(errors.Count == 1 ? $"Annotation mistake: {errors[0]}" : $"{errors.Count} annotation mistakes, the first: {errors[0]}");
    }
}
