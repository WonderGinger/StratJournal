using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace Celeste.Mod.StratJournal;

public static class JournalFetch
{
    public const long MaxBytes = 200L << 20;
    public const string ManifestFile = "manifest.json";

    public static string ReleaseUrl(string repository)
    {
        string[] parts = repository?.Trim().Split('/') ?? Array.Empty<string>();
        bool valid = parts.Length == 2 && parts.All(p => p.Length > 0 && p != "." && p != ".."
            && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
        return valid ? $"https://github.com/{parts[0]}/{parts[1]}/releases/latest/download/strats.zip" : null;
    }

    public static string Unpack(Stream zip, string into)
    {
        Delete(into);
        Directory.CreateDirectory(into);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(into)) + Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            string path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return $"the release has a file outside its folder: {entry.FullName}";
            if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
            total += entry.Length;
            if (total > MaxBytes) return $"the release unpacks to more than {MaxBytes >> 20} MB";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        return null;
    }

    public static Version MinVersion(string folder, out string problem)
    {
        problem = null;
        string path = Path.Combine(folder, ManifestFile);
        if (!File.Exists(path)) { problem = $"there's no {ManifestFile}"; return null; }
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(path));
            if (manifest.RootElement.ValueKind == JsonValueKind.Object
                && manifest.RootElement.TryGetProperty("minVersion", out var value)
                && value.ValueKind == JsonValueKind.String && Version.TryParse(value.GetString(), out var min))
                return min;
            problem = $"{ManifestFile} has no minVersion like \"0.1.0\"";
        }
        catch (JsonException e) { problem = $"{ManifestFile} isn't JSON: {e.Message}"; }
        return null;
    }

    public readonly record struct Changes(int Added, int Updated, int Removed)
    {
        public bool Any => Added + Updated + Removed > 0;
    }

    public static Changes Compare(string published, string release)
    {
        var before = Strats(published);
        var after = Strats(release);
        int added = after.Keys.Count(k => !before.ContainsKey(k));
        int removed = before.Keys.Count(k => !after.ContainsKey(k));
        int updated = after.Count(s => before.TryGetValue(s.Key, out string old) && !SameFiles(old, s.Value));
        return new Changes(added, updated, removed);
    }

    static Dictionary<string, string> Strats(string root) =>
        !Directory.Exists(root) ? new Dictionary<string, string>()
        : Directory.EnumerateFiles(root, "*.tas", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(root, p).Replace('\\', '/'), p => p, StringComparer.OrdinalIgnoreCase);

    static bool SameFiles(string tas, string otherTas)
    {
        var a = Files(Path.GetDirectoryName(tas)!);
        var b = Files(Path.GetDirectoryName(otherTas)!);
        return a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out string other) && File.ReadAllBytes(f.Value).AsSpan().SequenceEqual(File.ReadAllBytes(other)));
    }

    static Dictionary<string, string> Files(string folder) =>
        Directory.EnumerateFiles(folder).ToDictionary(p => Path.GetFileName(p), p => p, StringComparer.OrdinalIgnoreCase);

    public static void Swap(string release, string published)
    {
        string old = OldPath(published);
        Delete(old);
        if (Directory.Exists(published)) Move(published, old);
        try { Move(release, published); }
        catch (Exception) when (Directory.Exists(old) && !Directory.Exists(published))
        {
            Move(old, published);
            throw;
        }
        Delete(old);
    }

    public static void Recover(string published)
    {
        string old = OldPath(published);
        if (!Directory.Exists(published) && Directory.Exists(old)) Move(old, published);
    }

    public static void Delete(string folder)
    {
        if (Directory.Exists(folder)) RetryWhileHeld(() => Directory.Delete(folder, recursive: true));
    }

    static void Move(string from, string to) => RetryWhileHeld(() => Directory.Move(from, to));

    static void RetryWhileHeld(Action moveOrDelete)
    {
        var giveUp = DateTime.UtcNow.AddSeconds(1);
        while (true)
            try { moveOrDelete(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && DateTime.UtcNow < giveUp) { Thread.Sleep(20); }
    }

    public static bool Empty(string published) =>
        !Directory.Exists(published) || !Directory.EnumerateFiles(published, "*.tas", SearchOption.AllDirectories).Any();

    public static string ReleasePath(string published) => Path.TrimEndingDirectorySeparator(published) + ".new";
    static string OldPath(string published) => Path.TrimEndingDirectorySeparator(published) + ".old";
}
