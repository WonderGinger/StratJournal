using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Celeste.Mod.StratJournal;

/// The journal's index file: every strat's entry with its file's size, time and hash, so unchanged
/// files aren't read again and what the game worked out about them is kept. It's plain JSON, so
/// other tools (the training dashboard) can read it too.
public static class JournalCache
{
    public const int Version = 7;

    sealed class IndexFile
    {
        public int Version { get; set; }
        public List<JournalEntry> Strats { get; set; } = new();
    }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// The cached entries by path. Empty when there's no index yet; empty with an error when it's
    /// from another version or can't be read (it's rebuilt from the files).
    public static Dictionary<string, JournalEntry> Load(string path, out string error)
    {
        error = null;
        var entries = new Dictionary<string, JournalEntry>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return entries;
        try
        {
            var file = JsonSerializer.Deserialize<IndexFile>(File.ReadAllText(path), Json);
            if (file?.Version != Version) { error = $"it's version {file?.Version}, not {Version}"; return entries; }
            foreach (var entry in file.Strats.Where(e => !string.IsNullOrEmpty(e?.Path))) entries[entry.Path] = entry;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            error = e.Message;
        }
        return entries;
    }

    /// Writes the index: a temp file moved over the old one.
    public static void Save(string path, IEnumerable<JournalEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string json = JsonSerializer.Serialize(new IndexFile { Version = Version, Strats = entries.ToList() }, Json);
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
    }

    /// Every strat in the folders, in their order: the cached entry when its file is unchanged (same
    /// size and time, or else the same content), the file read again otherwise. `changed` says
    /// whether the index differs from the cache; `problems` lists folders that couldn't be read.
    public static List<JournalEntry> Refresh(IEnumerable<(string Root, string Prefix)> folders, Dictionary<string, JournalEntry> cached,
        out bool changed, out List<string> problems)
    {
        changed = false;
        problems = new List<string>();
        var entries = new List<JournalEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, prefix) in folders)
        {
            List<(string Path, string Folder)> files;
            try { files = JournalIndex.Files(root, prefix); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                problems.Add($"{root}: {e.Message}");
                continue;
            }
            foreach (var (path, folder) in files)
            {
                if (!seen.Add(path)) continue;
                cached.TryGetValue(path, out var old);
                if (old != null && old.Folder == folder && old.ReadError == null && Unchanged(path, old))
                {
                    entries.Add(old);
                    continue;
                }
                var entry = JournalIndex.Read(path, folder);
                changed = true;
                if (old != null && old.Folder == folder && entry.ReadError == null && old.Hash.Length > 0 && entry.Hash == old.Hash
                    && entry.ResultsStamp == old.ResultsStamp)
                {
                    // the same content with a new time: keep what was worked out about it
                    (old.Size, old.Modified) = (entry.Size, entry.Modified);
                    entry = old;
                }
                entries.Add(entry);
            }
        }
        if (cached.Keys.Any(path => !seen.Contains(path))) changed = true;
        return entries;
    }

    static bool Unchanged(string path, JournalEntry old)
    {
        var info = new FileInfo(path);
        // a new or changed Frame Checker run counts as a change too
        return info.Exists && info.Length == old.Size && info.LastWriteTimeUtc == old.Modified
            && JournalIndex.ResultsStamp(path) == old.ResultsStamp;
    }
}
