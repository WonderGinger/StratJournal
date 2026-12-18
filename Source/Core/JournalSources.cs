using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// Where strats come from: the published folder a fetch fills, and an author's working copies
/// (in Author Mode). A working copy's strat folder stands in for the published one at the same
/// path, relative to each folder's root (`strats/4a/old-trail/c-09_second-blockless`).
public static class JournalSources
{
    /// A folder's path as copied: trimmed, without the quotes Explorer's Copy as path adds; null
    /// when there's nothing or more than one line.
    public static string PastedFolder(string text)
    {
        text = text?.Trim() ?? "";
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Trim();
        return text.Length == 0 || text.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0 ? null : text;
    }

    /// Whether two folder paths are the same but for case and a final separator.
    public static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a.Trim()), Path.TrimEndingDirectorySeparator(b.Trim()), StringComparison.OrdinalIgnoreCase);

    /// A file's folder relative to a root, with '/' separators: "" at the top, null outside it.
    public static string StratFolder(string root, string path)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetDirectoryName(Path.GetFullPath(path)) ?? "").Replace('\\', '/');
        if (relative == ".") return "";
        return relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
    }

    /// The entries without the published ones a working copy stands in for, each marked Local
    /// when it's from a working copy. Files at a folder's top stand in for nothing.
    public static List<JournalEntry> Shadow(IReadOnlyList<JournalEntry> entries, string published, IReadOnlyList<string> working)
    {
        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            e.Local = false;
            foreach (string root in working)
            {
                if (StratFolder(root, e.Path) is not string folder) continue;
                e.Local = true;
                if (folder.Length > 0) local.Add(folder);
                break;
            }
        }
        return entries.Where(e => e.Local || !(StratFolder(published, e.Path) is { Length: > 0 } folder && local.Contains(folder))).ToList();
    }
}
