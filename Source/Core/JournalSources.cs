using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Celeste.Mod.StratJournal;

public static class JournalSources
{
    public static string PastedFolder(string text)
    {
        text = text?.Trim() ?? "";
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Trim();
        return text.Length == 0 || text.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0 ? null : text;
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a.Trim()), Path.TrimEndingDirectorySeparator(b.Trim()), StringComparison.OrdinalIgnoreCase);

    public static string StratFolder(string root, string path)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetDirectoryName(Path.GetFullPath(path)) ?? "").Replace('\\', '/');
        if (relative == ".") return "";
        return relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
    }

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
