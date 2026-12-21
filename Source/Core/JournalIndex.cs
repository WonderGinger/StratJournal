using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Celeste.Mod.StratJournal;

/// One strat in the journal, from its .tas file's header lines, sections, room labels and console
/// load, plus what the game worked out about it (chapter, rooms, suggestions). It's also one row of
/// the index file other tools read.
public sealed class JournalEntry
{
    public string Path { get; init; } = "";
    /// The folder it's in, as shown in the menu: relative to its journal folder with '/'
    /// separators, after the folder's own name for extra folders; "" at the main folder's top.
    public string Folder { get; init; } = "";
    /// The file's size, time and SHA-256, to know when it has to be read again.
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public string Hash { get; set; } = "";
    /// From an author's working copy, read in Author Mode (JournalSources).
    [JsonIgnore] public bool Local { get; set; }

    /// `# @Strat, name`, or "". Most strats have no name of their own: they're entries for a room
    /// (JournalRooms.Label says what to call one).
    public string Name { get; set; } = "";
    /// Whether `# @Strat` gives it a name.
    public bool Named { get; set; }
    /// Whether it has a `# @Strat` line, which lists it in the journal (when it can be watched);
    /// files without one are drafts (Frame Checker experiments, work in progress) and aren't shown.
    public bool Listed { get; set; }
    public List<string> Tags { get; set; } = new();
    public string Note { get; set; } = "";
    public string Category { get; set; } = "";
    /// `# @Checkpoint, name`: one of its chapter side's checkpoints, as the game names them.
    public string Checkpoint { get; set; } = "";
    /// `# @Credit, a, b`: its authors.
    public List<string> Credits { get; set; } = new();
    /// `# @Date`: a day, month or year (2026-12-14, 2026-12, 2026), or "". They compare as text.
    public string Date { get; set; } = "";
    /// The room it's about: `# @Room`, else its one room label; null when neither says.
    public string StratRoom { get; set; }
    /// The first console load's chapter (an ID or SID) and side (0 A, 1 B, 2 C).
    public string Area { get; set; }
    public int Side { get; set; }
    /// Its room, or its position for a position start.
    public string Room { get; set; }
    public float? StartX { get; set; }
    public float? StartY { get; set; }
    /// The console load's room, then the rooms its room labels name, without repeats. The game
    /// adds a position start's room first.
    public List<string> Rooms { get; set; } = new();
    /// Its `# @Section` lines.
    public List<Section> Sections { get; set; } = new();
    public int Annotations { get; set; }
    public int FrameCheckerLines { get; set; }
    /// Mistakes in its annotations, "line N: …".
    public List<string> Errors { get; set; } = new();
    /// Set when the file couldn't be read.
    public string ReadError { get; set; }

    // the Frame Checker export published with the strat: experiment.csv beside it
    /// Its path, when it's there and fits the strat.
    public string Results { get; set; }
    public int ResultsTrials { get; set; }
    /// experiment.csv's and experiment_durations.csv's sizes and times folded together, to notice
    /// a new one; 0 without experiment.csv, UnreadStamp when they couldn't be read.
    public long ResultsStamp { get; set; }
    /// The path of experiment_durations.csv beside it, when it fits the strat and its results: its
    /// trials can be watched as variations.
    public string Durations { get; set; }

    // worked out in the game: the chapter as installed
    public string AreaSid { get; set; }
    public string Chapter { get; set; }
    /// Which version of that working-out the entry has; older ones are worked out again.
    public int Resolved { get; set; }

    [JsonIgnore] public bool LoadsLevel => Area != null;
    /// Whether it can be watched here: it loads a chapter that's installed.
    [JsonIgnore] public bool Watchable => LoadsLevel && Chapter != null;
    /// Whether a `# @Check` on a `# range:` line needs the Frame Checker results; set while reading the file.
    [JsonIgnore] public bool WantsResults { get; set; }
    /// The chapter and side, e.g. "The Summit A", or null when the chapter isn't installed.
    [JsonIgnore] public string ChapterSide => Chapter == null ? null : $"{Chapter} {"ABC"[Math.Clamp(Side, 0, 2)]}";
}

/// Every strat in a journal folder: .tas files in it and its sub-folders, except in folders whose
/// names start with '.' or '_' (a place for files other strats Read).
public static class JournalIndex
{
    public const long MaxFileSize = 4 << 20;
    /// The Frame Checker export published with a strat, beside its .tas (one strat per folder).
    public const string ResultsFile = "experiment.csv";
    // no files' stamp, so they're read again next time
    const long UnreadStamp = -1;
    // a day, a month or a year
    static readonly string[] DateFormats = { "yyyy-MM-dd", "yyyy-MM", "yyyy" };

    /// The strats in a folder. A prefix (an extra folder's name) goes before their folders.
    public static List<JournalEntry> Load(string root, string prefix = "") =>
        Files(root, prefix).Select(f => Read(f.Path, f.Folder)).ToList();

    /// The .tas files of a folder with the folders they're shown under, sorted.
    public static List<(string Path, string Folder)> Files(string root, string prefix = "")
    {
        if (!Directory.Exists(root)) return new();
        return Directory.EnumerateFiles(root, "*.tas", SearchOption.AllDirectories)
            .Select(path => (path, folder: Folder(root, path)))
            .Where(f => f.folder != null)
            .OrderBy(f => f.folder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => System.IO.Path.GetFileName(f.path), StringComparer.OrdinalIgnoreCase)
            .Select(f => (f.path, prefix.Length == 0 ? f.folder : f.folder.Length == 0 ? prefix : prefix + "/" + f.folder))
            .ToList();
    }

    /// The file's folder relative to the root, or null if it's in a skipped folder.
    static string Folder(string root, string path)
    {
        string relative = System.IO.Path.GetRelativePath(root, System.IO.Path.GetDirectoryName(path) ?? root).Replace('\\', '/');
        if (relative == ".") return "";
        return relative.Split('/').Any(part => part.StartsWith('.') || part.StartsWith('_')) ? null : relative;
    }

    public static JournalEntry Read(string path, string folder)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxFileSize)
                return new JournalEntry { Path = path, Folder = folder, Size = info.Length, Modified = info.LastWriteTimeUtc, ReadError = "too big for a strat" };
            byte[] bytes = File.ReadAllBytes(path);
            string text = Text(bytes);
            var entry = Parse(text, path, folder);
            AttachResults(entry, text.Replace("\r\n", "\n").Split('\n'));
            if (entry.WantsResults && entry.ResultsStamp == 0)
                entry.Errors.Add($"a # @Check on a # range: line is placed by the Frame Checker results: put the export ({ResultsFile}) beside the strat");
            entry.Size = info.Length;
            entry.Modified = info.LastWriteTimeUtc;
            entry.Hash = Hash(bytes);
            return entry;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new JournalEntry { Path = path, Folder = folder, ReadError = e.Message };
        }
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // UTF-8, without a byte order mark
    static string Text(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public static JournalEntry Parse(string text, string path, string folder = "")
    {
        var scan = TasScan.Read(path, text);
        var entry = new JournalEntry
        {
            Path = path, Folder = folder,
            Area = scan.LoadArea, Side = scan.LoadSide, Room = scan.LoadRoom, StartX = scan.LoadX, StartY = scan.LoadY,
            FrameCheckerLines = scan.FrameCheckerLines,
        };
        if (scan.LoadRoom != null) entry.Rooms.Add(scan.LoadRoom);
        entry.Rooms.AddRange(scan.Rooms.Where(r => r != scan.LoadRoom));

        string room = null;
        int stratLine = 0;
        foreach (var c in scan.Comments)
        {
            var line = AnnotationLine.Parse(c.Text);
            if (line == null || line.Error != null || !AnnotationKinds.Header.Contains(line.Kind)) continue;
            string value = string.Join(line.Separator, line.Args).Trim();
            switch (line.Kind.ToLowerInvariant())
            {
                case "strat":
                    (entry.Listed, stratLine) = (true, c.Line);
                    if (value.Length > 0) (entry.Name, entry.Named) = (value, true);
                    break;
                case "tags":
                    entry.Tags.AddRange(line.Args.Select(t => t.Trim()).Where(t => t.Length > 0));
                    break;
                case "note":
                    entry.Note = entry.Note.Length == 0 ? value : entry.Note + "\n" + value;
                    break;
                case "category":
                    entry.Category = value;
                    break;
                case "checkpoint":
                    entry.Checkpoint = value;
                    break;
                case "credit":
                    entry.Credits.AddRange(line.Args.Select(a => a.Trim()).Where(a => a.Length > 0));
                    break;
                case "date":
                    if (DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) entry.Date = value;
                    else entry.Errors.Add($"line {c.Line}: Date \"{value}\" isn't a date like 2026-12-14, 2026-12 or 2026");
                    break;
                case "room":
                    room = value.StartsWith("lvl_") ? value.Substring(4) : value;
                    break;

            }
        }
        // a listed strat is about one room: the line naming it, else its one room label
        entry.StratRoom = room ?? (scan.Rooms.Count == 1 ? scan.Rooms[0] : null);
        if (entry.Listed && entry.StratRoom == null)
            entry.Errors.Add($"line {stratLine}: say which room it's about with # @Room, name: it has {(scan.Rooms.Count == 0 ? "no room labels" : $"{scan.Rooms.Count} room labels")}");
        if (entry.Listed && entry.Checkpoint.Length == 0)
            entry.Errors.Add($"line {stratLine}: say which checkpoint it's in with # @Checkpoint, name");

        // with Read or Repeat the frames here are incomplete: check only what doesn't depend on them
        var timeline = scan.HasIncludes
            ? AnnotationTimeline.Build(scan.Comments, int.MaxValue, f => Math.Max(1, scan.LineLength(f)), _ => scan.Lines)
            : AnnotationTimeline.Build(scan.Comments, scan.TotalFrames, scan.LineLength, _ => scan.Lines);
        entry.Annotations = timeline.Annotations.Count;
        entry.WantsResults = timeline.RangeWithoutResults;
        entry.Sections.AddRange(timeline.Sections);
        entry.Errors.AddRange(timeline.Errors.Select(e => $"line {e.Line}: {e.Message}"));
        return entry;
    }


    public static long ResultsStamp(string stratPath)
    {
        string folder = System.IO.Path.GetDirectoryName(stratPath) ?? "";
        var csv = new FileInfo(System.IO.Path.Combine(folder, ResultsFile));
        if (!csv.Exists) return 0;
        var durations = new FileInfo(System.IO.Path.Combine(folder, FrameCheckerDurations.FileName));
        long stamp = csv.LastWriteTimeUtc.Ticks ^ (csv.Length << 40);
        return durations.Exists ? stamp ^ (durations.LastWriteTimeUtc.Ticks << 1) ^ (durations.Length << 48) : stamp;
    }

    /// The experiment.csv beside the strat, when it fits: the folder holds only this strat, and the
    /// export's side and ranges match the strat's. A problem is a mistake of the strat's, which is
    /// still listed.
    static void AttachResults(JournalEntry entry, string[] lines)
    {
        try { ReadResults(entry, lines); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // open in another program, say
            entry.Errors.Add($"couldn't read its Frame Checker results: {e.Message}");
            entry.ResultsStamp = UnreadStamp;
        }
    }

    static void ReadResults(JournalEntry entry, string[] lines)
    {
        entry.ResultsStamp = ResultsStamp(entry.Path);
        if (entry.ResultsStamp == 0) return;
        string folder = System.IO.Path.GetDirectoryName(entry.Path) ?? "";
        if (Directory.GetFiles(folder, "*.tas").Length > 1) { entry.Errors.Add($"{ResultsFile} is in a folder with more than one strat"); return; }
        var run = FrameCheckerRun.Parse(File.ReadAllText(System.IO.Path.Combine(folder, ResultsFile)), out string error);
        string problem = error ?? (run.AreaMode != entry.Side ? $"it's for side {"ABC"[Math.Clamp(run.AreaMode, 0, 2)]}" : run.Mismatch(FrameCheckerRun.RangesIn(lines)));
        if (problem != null) { entry.Errors.Add($"{ResultsFile} doesn't fit: {problem}"); return; }
        entry.Results = System.IO.Path.Combine(folder, ResultsFile);
        entry.ResultsTrials = run.Trials.Count;

        // the durations Frame Checker writes beside the export: each trial's frames, to watch it
        string path = System.IO.Path.Combine(folder, FrameCheckerDurations.FileName);
        if (!File.Exists(path)) return;
        var durations = FrameCheckerDurations.Parse(File.ReadAllText(path), out error);
        problem = error ?? durations.Mismatch(lines, run);
        if (problem != null) entry.Errors.Add($"{FrameCheckerDurations.FileName} doesn't fit: {problem}");
        else entry.Durations = path;
    }
}