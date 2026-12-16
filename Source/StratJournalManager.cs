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
    const int LoopDelay = 30, StartTimeout = 600, ErrorsShown = 8;

    static StratJournalSettings Settings => StratJournalModule.Settings;

    /// The published strats: only a fetch writes here.
    public static string FetchedPath => Path.Combine(Everest.PathSettings, "StratJournal", "fetched");

    /// Author Mode is on and there are working copies to read (Settings.Folders).
    public static bool AuthorMode => Settings.AuthorMode && WorkingCopies.Count > 0;

    static List<string> WorkingCopies => Settings.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();

    /// The one file Watch plays (see PlaybackFile); Studio can keep it open.
    public static string PlaybackPath => Path.Combine(Everest.PathSettings, "StratJournal", "playback.tas");

    /// The strats people browse: those with a `#@ Strat` line that can be watched here. The index
    /// holds drafts too. Mistakes are for the strat's author: the log, and Studio while it plays.
    public static List<JournalEntry> Entries { get; private set; } = new();
    /// The annotations of CelesteTAS's current file, rebuilt after each of its parses.
    public static AnnotationTimeline Timeline { get; private set; } = AnnotationTimeline.Empty;
    /// The strat being watched, or null.
    public static JournalEntry Watching { get; private set; }

    // the strat last copied into the playback file, its scan (for seeking), the playback file's
    // lines mapped to the strat's, and the input line a seek split (its first frame and all its
    // frames, so for=line and Frame Checker lines still see the whole line)
    static string playbackSource;
    static TasScan playbackScan;
    static PlaybackFile playback;
    static (int Frame, int Frames) split = (-1, 0);
    // CelesteTAS's file before watching, given back after: Studio sends its file only when it
    // connects or opens one, so its play key would keep playing the strat
    static string fileBefore;
    static bool sawRunning, atEnd;
    static int startFrames, endFrames;
    static string shownErrors;
    // the last Frame Checker export read for a window, by its path and stamp
    static (string Path, long Stamp, FrameCheckerRun Run) results;

    public static void Load()
    {
        On.Monocle.Engine.Update += OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread += AnnotationLayers.AddTo;
    }

    public static void Initialize()
    {
        typeof(TasApi).ModInterop();
    }

    public static void Unload()
    {
        StopWatching();
        On.Monocle.Engine.Update -= OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread -= AnnotationLayers.AddTo;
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

        foreach (var entry in entries.Where(e => e.Resolved != ResolveVersion))
        {
            // a file read anew: work it out, and say once what's wrong with it
            Resolve(entry);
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
    const int ResolveVersion = 3;
    static readonly Dictionary<(string Sid, int Side), Dictionary<string, string>> sectionsByChapter = new();

    /// The chapter as installed, a position start's room, where the strat's room is on the map, and
    /// suggestions for the checkpoint and credit (from the file name, else from the map).
    static void Resolve(JournalEntry entry)
    {
        entry.Resolved = ResolveVersion;
        string fileName = Path.GetFileNameWithoutExtension(entry.Path);
        entry.CreditSuggestion = FileNameHints.Credit(fileName);
        (entry.AreaSid, entry.Chapter, entry.CheckpointSuggestion, entry.CheckpointFrom) = (null, null, null, null);
        entry.RoomCheckpoint = null;
        if (Area(entry) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side]?.MapData is not MapData map) return;
        entry.AreaSid = area.SID;
        entry.Chapter = Dialog.Clean(area.Name);
        AddStartRoom(entry, map);

        var sections = Sections(area, entry.Side);
        if (entry.StratRoom != null && sections.TryGetValue(entry.StratRoom, out string section)) entry.RoomCheckpoint = section;

        var checkpoints = Checkpoints(area, entry.Side);
        if (FileNameHints.Checkpoint(fileName, checkpoints.Select(c => c.Name)) is string named)
            (entry.CheckpointSuggestion, entry.CheckpointFrom) = (named, "file name");
        else if ((entry.StratRoom ?? entry.Rooms.FirstOrDefault()) is string room && sections.TryGetValue(room, out string first))
            (entry.CheckpointSuggestion, entry.CheckpointFrom) = (first, "map");
    }

    /// A chapter side's checkpoints in order, as (first room, name): its start, then the rest.
    static List<(string Room, string Name)> Checkpoints(AreaData area, int side)
    {
        var mode = area.Mode[side];
        var list = new List<(string, string)>();
        if (mode.MapData?.StartLevel()?.Name is string start) list.Add((start, Dialog.Clean("overworld_start")));
        foreach (var checkpoint in mode.Checkpoints ?? Array.Empty<CheckpointData>())
            list.Add((checkpoint.Level, Dialog.Has(checkpoint.Name) ? Dialog.Clean(checkpoint.Name) : checkpoint.Level));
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

    /// Where a strat's checkpoint (JournalRooms.Checkpoint) comes in its chapter side, or
    /// int.MaxValue when it isn't one of them.
    public static int CheckpointOrder(JournalEntry entry)
    {
        if (entry.AreaSid == null || AreaData.Get(entry.AreaSid) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side] == null)
            return int.MaxValue;
        int index = Checkpoints(area, entry.Side).FindIndex(c => string.Equals(c.Name, JournalRooms.Checkpoint(entry), StringComparison.OrdinalIgnoreCase));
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

    /// Copies a strat into the playback file and plays it through CelesteTAS: from its start at the
    /// author's speeds, or from a section at the viewer's (it fast-forwards there first). Its console
    /// load takes the game there, closing any menu. False when it can't start (said in a popup).
    public static bool Watch(JournalEntry entry, Section? from = null)
    {
        if (!File.Exists(entry.Path)) { Say($"{entry.Name}: its file is gone"); return false; }
        if (!entry.LoadsLevel) { Say($"{entry.Name}: needs a console load line to watch from here"); return false; }
        TasScan scan;
        try { scan = TasScan.Read(entry.Path, File.ReadAllText(entry.Path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Couldn't read {entry.Path}: {e.Message}"); return false; }

        bool seekable = Seeking.CanSeek(scan);
        int saveLine = seekable ? Seeking.SavePoint(scan).Line : 0;
        // from a section, still with the author's timing after it
        var plan = from is not Section section ? PlaybackPlan.FromStart(saveLine)
            : seekable ? Seeking.Plan(scan, section.Frame, authorSpeeds: true)
            : new PlaybackPlan { AuthorSpeeds = false, TargetLine = section.Line };
        if (!WritePlayback(entry.Path, scan, plan)) return false;

        if (Watching == null && !SamePath(TasBridge.FilePath, PlaybackPath)) fileBefore = TasBridge.FilePath;
        Watching = entry;
        HasAuthorTiming = PlaybackFile.HasTiming(scan.Lines);
        PlaybackControls.Began(entry, from?.Frame, plan.AuthorSpeeds, settle: Engine.Scene is Overworld);
        Restart();
        return true;
    }

    /// Plays the strat being watched again, stopping after `played` frames (paused there), with the
    /// author's timing after it or at the viewer's speed. False when it can't (a strat with Read,
    /// Repeat or Play).
    public static bool SeekTo(int played, bool author = false)
    {
        if (Watching == null || playbackSource == null || playbackScan == null || !Seeking.CanSeek(playbackScan)) return false;
        if (!WritePlayback(playbackSource, playbackScan, Seeking.Plan(playbackScan, played, author))) return false;
        Restart();
        return true;
    }

    /// Where a loop or a play from the end starts: where the strat proper starts, the author's first
    /// `***S`, else the first frame Madeline was in control, else the start.
    public static int StartFrame => playbackScan?.SaveStateFrame ?? Math.Max(0, GhostFrames.FirstInControl);

    public static bool CanSeek => playbackScan != null && Seeking.CanSeek(playbackScan);

    /// Whether the strat being watched has `#@ Speed` or `#@ Pause` lines (the bar's toggle).
    public static bool HasAuthorTiming { get; private set; }

    static bool WritePlayback(string strat, TasScan scan, PlaybackPlan plan)
    {
        try
        {
            var file = PlaybackFile.Build(scan.Lines, Path.GetDirectoryName(Path.GetFullPath(strat)), plan);
            Directory.CreateDirectory(Path.GetDirectoryName(PlaybackPath)!);
            File.WriteAllLines(PlaybackPath + ".tmp", file.Lines);
            File.Move(PlaybackPath + ".tmp", PlaybackPath, true);
            (playbackSource, playbackScan, playback) = (strat, scan, file);
            split = plan.TargetOffset > 0 && plan.TargetLine > 0 && scan.InputLines.FirstOrDefault(l => l.Line == plan.TargetLine) is { Frames: > 0 } line
                ? (line.Frame, line.Frames) : (-1, 0);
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
        sawRunning = atEnd = false;
        startFrames = endFrames = 0;
        TasBridge.Play(PlaybackPath);
    }

    public static void StopWatching(bool stopTas = true)
    {
        if (Watching == null) return;
        if (stopTas) TasBridge.Stop();
        Watching = null;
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
        if (Watching == null) return;
        PlaybackControls.Update();
        // a restart (Restart, a seek, the loop) stops the run before it starts the new one
        if (Watching == null || TasBridge.PlayPending) return;
        // the last frame as a frame advance: CelesteTAS pauses at the draft's end all the same, but
        // only toasts about it (how to stop it pausing) when it was running
        if (TasBridge.Playing && !TasBridge.FastForwarding && TasBridge.TotalFrames > 0 && TasBridge.Played == TasBridge.TotalFrames - 1)
            TasBridge.Advance();
        bool loop = Settings.Loop;
        if (TasBridge.Running)
        {
            sawRunning = true;
            int total = TasBridge.TotalFrames;
            atEnd = total > 0 && TasBridge.Frame >= total - 1;
            // CelesteTAS pauses at the end of a draft (a file without a *Time line), as strats are
            if (!(loop && atEnd && TasBridge.Paused)) { endFrames = 0; return; }
        }
        else if (!sawRunning && ++startFrames <= StartTimeout) return;
        else if (!(loop && atEnd))
        {
            // stopped, or never started
            StopWatching(stopTas: false);
            return;
        }
        // at the end with Loop on: again after a moment from where the strat proper starts, with the
        // author's timing or at the viewer's speed as it was (a strat it can't seek in, from the top)
        if (++endFrames < LoopDelay) return;
        if (CanSeek) PlaybackControls.PlayFrom(StartFrame);
        else Restart();
    }

    // ---- timed pauses ----------------------------------------------------------------

    /// The `#@ Pause` holding playback now, or null.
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
        // a strat the viewer has taken over (PlaybackControls.ViewerMode) plays without them
        bool showing = Settings.Annotations && Timeline.HasAnnotationLines && TasBridge.Running && !TasBridge.FastForwarding
            && !(Watching != null && PlaybackControls.ViewerMode);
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

    // ---- annotations -----------------------------------------------------------------

    // after each parse of CelesteTAS's file (a file it couldn't parse has no inputs: an empty timeline)
    static void RebuildTimeline()
    {
        var comments = TasBridge.Comments(out int frames, out var lineLength, out var fileLines);
        if (playback != null && playbackSource != null && string.Equals(TasBridge.FilePath, PlaybackPath, StringComparison.OrdinalIgnoreCase))
            comments = AsStrat(comments, ref lineLength);
        var timeline = frames == 0 ? AnnotationTimeline.Empty : AnnotationTimeline.Build(comments, frames, lineLength, fileLines, ResultsFor);
        var errors = timeline.Errors;
        foreach (var error in errors) Logger.Warn(Tag, error.ToString());
        if (frames > 0) ShareWithFrameChecker(TasBridge.FilePath);
        Timeline = timeline;
        ShowErrors(errors);
    }

    // the playback file's comments as the strat's (its file and lines, without the breakpoints added
    // there), so mistakes name the strat's lines and Frame Checker lines are read from it; a line a
    // seek split keeps its whole length
    static List<TasComment> AsStrat(IReadOnlyList<TasComment> comments, ref Func<int, int> lineLength)
    {
        stratComments.Clear();
        foreach (var c in comments)
        {
            if (!string.Equals(c.File, PlaybackPath, StringComparison.OrdinalIgnoreCase)) { stratComments.Add(c); continue; }
            int line = playback.StratLine(c.Line);
            if (line > 0) stratComments.Add(new TasComment(c.Frame, playbackSource, line, c.Text));
        }
        if (split.Frame >= 0)
        {
            var inner = lineLength;
            var (frame, length) = split;
            lineLength = f => f == frame ? length : inner(f);
        }
        return stratComments;
    }

    static readonly List<TasComment> stratComments = new();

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
        string strat = string.Equals(file, PlaybackPath, StringComparison.OrdinalIgnoreCase) ? playbackSource : file;
        if (strat == null || (stamp = JournalIndex.ResultsStamp(strat)) == 0) return null;
        string folder = Path.GetDirectoryName(strat) ?? "";
        try { return Directory.GetFiles(folder, "*.tas").Length == 1 ? Path.Combine(folder, JournalIndex.ResultsFile) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static (string Source, long Stamp, DateTime Written) shared;

    // Frame Checker's in-game import (its ImportCSV key) reads one file in the game folder, the one
    // its export writes: the playing strat's export goes there, again only when either changes
    static void ShareWithFrameChecker(string file)
    {
        if (ExportBeside(file, out long stamp) is not string csv || !Everest.Modules.Any(m => m.Metadata?.Name == "FrameChecker")) return;
        string target = Path.Combine(Everest.PathGame, "FrameChecker", JournalIndex.ResultsFile);
        if (shared.Source == csv && shared.Stamp == stamp && File.GetLastWriteTimeUtc(target) == shared.Written) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(csv, target + ".tmp", true);
            File.Move(target + ".tmp", target, true);
            shared = (csv, stamp, File.GetLastWriteTimeUtc(target));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logger.Warn(Tag, $"Couldn't copy {csv} for Frame Checker: {e.Message}"); }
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
