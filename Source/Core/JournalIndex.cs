using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Celeste.Mod.StratJournal;

public sealed class JournalEntry
{
    public string Path { get; init; } = "";
    public string Folder { get; init; } = "";
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public string Hash { get; set; } = "";
    [JsonIgnore] public bool Local { get; set; }

    public string Name { get; set; } = "";
    public bool Named { get; set; }
    public bool Listed { get; set; }
    public List<string> Tags { get; set; } = new();
    public string Note { get; set; } = "";
    public string Category { get; set; } = "";
    public string Checkpoint { get; set; } = "";
    public List<string> Credits { get; set; } = new();
    public string Date { get; set; } = "";
    public string StratRoom { get; set; }
    public string Area { get; set; }
    public int Side { get; set; }
    public string Room { get; set; }
    public float? StartX { get; set; }
    public float? StartY { get; set; }
    public List<string> Rooms { get; set; } = new();
    public List<Section> Sections { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public string ReadError { get; set; }

    public long ResultsStamp { get; set; }

    public string AreaSid { get; set; }
    public string Chapter { get; set; }
    public int Resolved { get; set; }

    [JsonIgnore] public bool LoadsLevel => Area != null;
    [JsonIgnore] public bool Watchable => LoadsLevel && Chapter != null;
    [JsonIgnore] public bool WantsResults { get; set; }
    public static char SideLetter(int side) => "ABC"[Math.Clamp(side, 0, 2)];
    [JsonIgnore] public string ChapterSide => Chapter == null ? null : $"{Chapter} {SideLetter(Side)}";
}

public static class JournalIndex
{
    public const long MaxFileSize = 4 << 20;

    public static List<JournalEntry> Load(string root, string prefix = "") =>
        Files(root, prefix).Select(f => Read(f.Path, f.Folder)).ToList();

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
            var scan = TasScan.Read(path, text);
            var entry = Parse(scan, path, folder);
            var results = StratResults.Beside(path);
            entry.ResultsStamp = results.Stamp;
            if (results.For(scan).Problem is { } problem) entry.Errors.Add(problem);
            if (entry.WantsResults && results.Stamp == 0)
                entry.Errors.Add($"a # @Check on a # range: line is placed by the Frame Checker results: put the export ({StratResults.FileName}) beside the strat");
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

    static string Text(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public static JournalEntry Parse(string text, string path, string folder = "") => Parse(TasScan.Read(path, text), path, folder);

    static JournalEntry Parse(TasScan scan, string path, string folder)
    {
        var entry = new JournalEntry
        {
            Path = path, Folder = folder,
            Area = scan.LoadArea, Side = scan.LoadSide, Room = scan.LoadRoom, StartX = scan.LoadX, StartY = scan.LoadY,
        };
        if (scan.LoadRoom != null) entry.Rooms.Add(scan.LoadRoom);
        entry.Rooms.AddRange(scan.Rooms.Where(r => r != scan.LoadRoom));
        int stratLine = ReadFields(scan, entry);
        entry.StratRoom ??= scan.Rooms.Count == 1 ? scan.Rooms[0] : null;
        if (entry.Listed && entry.StratRoom == null)
            entry.Errors.Add($"line {stratLine}: say which room it's about with # @Room, name: it has {(scan.Rooms.Count == 0 ? "no room labels" : $"{scan.Rooms.Count} room labels")}");
        if (entry.Listed && entry.Checkpoint.Length == 0)
            entry.Errors.Add($"line {stratLine}: say which checkpoint it's in with # @Checkpoint, name");

        // with Read or Repeat the frames counted here are too few, so nothing may be past the end
        var timeline = AnnotationTimeline.Build(scan.HasIncludes
            ? scan.Parse with { Frames = int.MaxValue, LineLength = f => Math.Max(1, scan.LineLength(f)) } : scan.Parse);
        entry.WantsResults = timeline.RangeWithoutResults;
        entry.Sections.AddRange(timeline.Sections);
        entry.Errors.AddRange(timeline.Errors.Select(e => $"line {e.Line}: {e.Message}"));
        return entry;
    }

    static int ReadFields(TasScan scan, JournalEntry entry)
    {
        int stratLine = 0;
        foreach (var c in scan.Comments)
        {
            if (AnnotationKinds.Read(c.Text) is not StratReading { Value: var value } line) continue;
            switch (line.Field)
            {
                case StratField.Strat:
                    (entry.Listed, stratLine) = (true, c.Line);
                    if (value.Length > 0) (entry.Name, entry.Named) = (value, true);
                    break;
                case StratField.Note: entry.Note += (entry.Note.Length > 0 ? "\n" : "") + value; break;
                case StratField.Tags: entry.Tags.AddRange(line.Values); break;
                case StratField.Credit: entry.Credits.AddRange(line.Values); break;
                case StratField.Category: entry.Category = value; break;
                case StratField.Checkpoint: entry.Checkpoint = value; break;
                case StratField.Date: entry.Date = value; break;
                case StratField.Room: entry.StratRoom = TasScan.RoomName(value); break;
            }
        }
        return stratLine;
    }
}
