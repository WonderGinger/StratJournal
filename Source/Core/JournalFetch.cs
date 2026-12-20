using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace Celeste.Mod.StratJournal;

/// A release of the strats repository, from its zip to the published folder: unpacked beside the
/// published one, its manifest checked against this mod's version, then swapped in whole, so a
/// failed fetch leaves the journal as it was. Nothing here checks strats: the repository's CI did,
/// before the release existed.
public static class JournalFetch
{
    /// The most a release may unpack to.
    public const long MaxBytes = 200L << 20;
    public const string ManifestFile = "manifest.json";

    /// The latest release's zip for a repository ("owner/name"), or null when it isn't one.
    public static string ReleaseUrl(string repository)
    {
        string[] parts = repository?.Trim().Split('/') ?? Array.Empty<string>();
        bool valid = parts.Length == 2 && parts.All(p => p.Length > 0 && p != "." && p != ".."
            && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
        return valid ? $"https://github.com/{parts[0]}/{parts[1]}/releases/latest/download/strats.zip" : null;
    }

    /// Unpacks a release into `into`, emptied first; the problem, or null.
    public static string Unpack(Stream zip, string into)
    {
        if (Directory.Exists(into)) Directory.Delete(into, recursive: true);
        Directory.CreateDirectory(into);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(into)) + Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            string path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return $"the release has a file outside its folder: {entry.FullName}";
            // a folder's own entry
            if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
            total += entry.Length;
            if (total > MaxBytes) return $"the release unpacks to more than {MaxBytes >> 20} MB";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        return null;
    }

    /// The manifest's minVersion, when the folder's manifest reads; otherwise the problem.
    public static Version MinVersion(string folder, out string problem)
    {
        problem = null;
        string path = Path.Combine(folder, ManifestFile);
        if (!File.Exists(path)) { problem = $"the release has no {ManifestFile}"; return null; }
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

    /// How a release differs from the published folder, by strat: a .tas with the files beside it.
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
        int updated = after.Count(s => before.TryGetValue(s.Key, out string old) && !SameFolder(old, s.Value));
        return new Changes(added, updated, removed);
    }

    // each .tas by its path relative to the root, with its full path
    static Dictionary<string, string> Strats(string root) =>
        !Directory.Exists(root) ? new Dictionary<string, string>()
        : Directory.EnumerateFiles(root, "*.tas", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(root, p).Replace('\\', '/'), p => p, StringComparer.OrdinalIgnoreCase);

    // whether two strats' folders hold the same files with the same bytes
    static bool SameFolder(string tas, string otherTas)
    {
        var a = Files(Path.GetDirectoryName(tas)!);
        var b = Files(Path.GetDirectoryName(otherTas)!);
        return a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out string other) && File.ReadAllBytes(f.Value).AsSpan().SequenceEqual(File.ReadAllBytes(other)));
    }

    static Dictionary<string, string> Files(string folder) =>
        Directory.EnumerateFiles(folder).ToDictionary(p => Path.GetFileName(p), p => p, StringComparer.OrdinalIgnoreCase);

    /// Puts a checked release in place of the published folder. The old one is kept beside it
    /// until the new one is in, and put back if that fails.
    public static void Swap(string release, string published)
    {
        string old = OldPath(published);
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        if (Directory.Exists(published)) Directory.Move(published, old);
        try { Directory.Move(release, published); }
        catch (IOException) when (Directory.Exists(old) && !Directory.Exists(published))
        {
            Directory.Move(old, published);
            throw;
        }
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
    }

    /// After a swap the game didn't finish (it closed in between): the old folder back in place.
    public static void Recover(string published)
    {
        string old = OldPath(published);
        if (!Directory.Exists(published) && Directory.Exists(old)) Directory.Move(old, published);
    }

    /// Whether the published folder has no strats at all (or isn't there): the one time a fetch
    /// starts by itself.
    public static bool Empty(string published) =>
        !Directory.Exists(published) || !Directory.EnumerateFiles(published, "*.tas", SearchOption.AllDirectories).Any();

    public static string ReleasePath(string published) => Path.TrimEndingDirectorySeparator(published) + ".new";
    static string OldPath(string published) => Path.TrimEndingDirectorySeparator(published) + ".old";
}
