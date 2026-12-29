using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

public sealed class JournalQuery
{
    public string Text { get; set; } = "";
    public string Chapter { get; set; }
    public string Category { get; set; }

    public bool Matches(JournalEntry e)
    {
        if (Chapter != null && e.ChapterSide != Chapter) return false;
        if (Category != null && !JournalSearch.Categories(e).Any(c => Same(c, Category))) return false;

        var words = Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return true;
        string haystack = string.Join("\n", new[] { e.Name, e.Note, e.ChapterSide ?? e.Area ?? "", e.Checkpoint, e.Category, e.Date }
            .Concat(e.Credits).Concat(e.Tags).Concat(e.Sections.Select(s => s.Name)).Concat(e.Rooms));
        return words.All(w =>
            DateBound(w, "after:") is string after ? e.Date.Length > 0 && string.CompareOrdinal(e.Date, after) >= 0
            : DateBound(w, "before:") is string before ? e.Date.Length > 0 && string.CompareOrdinal(e.Date, before) < 0
            : haystack.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    static string DateBound(string word, string prefix)
    {
        if (!word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string bound = word.Substring(prefix.Length);
        return bound.Length is 4 or 7 or 10 && bound.All(c => char.IsAsciiDigit(c) || c == '-') ? bound : null;
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public static class JournalSearch
{
    public static List<JournalEntry> Find(IEnumerable<JournalEntry> entries, JournalQuery query) => entries.Where(query.Matches).ToList();

    public static List<string> Values(IEnumerable<JournalEntry> entries, Func<JournalEntry, IEnumerable<string>> field) =>
        entries.SelectMany(field)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static IEnumerable<string> Categories(JournalEntry e) =>
        e.Category.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0);

    public static bool InChapter(JournalEntry e, string areaSid, int side) => e.AreaSid == areaSid && e.Side == side;

    public static NearbyStrats Nearby(IEnumerable<JournalEntry> entries, string areaSid, int side, string room, string checkpoint)
    {
        var nearby = new NearbyStrats();
        foreach (var e in entries.Where(e => InChapter(e, areaSid, side)))
        {
            if (e.Rooms.Contains(room)) nearby.Room.Add(e);
            else if (checkpoint != null && string.Equals(e.Checkpoint, checkpoint, StringComparison.OrdinalIgnoreCase)) nearby.Checkpoint.Add(e);
            else nearby.Chapter.Add(e);
        }
        return nearby;
    }
}

public sealed class NearbyStrats
{
    public List<JournalEntry> Room { get; } = new();
    public List<JournalEntry> Checkpoint { get; } = new();
    public List<JournalEntry> Chapter { get; } = new();
}
