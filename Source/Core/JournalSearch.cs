using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// What a search asks for. An empty field matches every strat. The text matches when each of its
/// words is somewhere in the name, file name, note, tags, sections, rooms, chapter, checkpoint,
/// category or credit.
public sealed class JournalQuery
{
    public string Text { get; set; } = "";
    /// A chapter and side as JournalEntry.ChapterSide gives them ("The Summit A").
    public string Chapter { get; set; }
    public string Checkpoint { get; set; }
    public string Room { get; set; }
    public string Category { get; set; }
    public string Tag { get; set; }
    public string Credit { get; set; }
    /// True for strats with mistakes, false for strats without.
    public bool? Mistakes { get; set; }

    public bool Matches(JournalEntry e)
    {
        if (Chapter != null && e.ChapterSide != Chapter) return false;
        if (Checkpoint != null && !Same(e.EffectiveCheckpoint, Checkpoint)) return false;
        // room names are case-sensitive in Celeste
        if (Room != null && !e.Rooms.Contains(Room)) return false;
        if (Category != null && !JournalSearch.Categories(e).Any(c => Same(c, Category))) return false;
        if (Tag != null && !e.Tags.Any(t => Same(t, Tag))) return false;
        if (Credit != null && !Same(e.EffectiveCredit, Credit)) return false;
        if (Mistakes is bool mistakes && (e.Errors.Count > 0 || e.ReadError != null) != mistakes) return false;

        var words = Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return true;
        string haystack = string.Join("\n", new[] { e.Name, System.IO.Path.GetFileNameWithoutExtension(e.Path), e.Note,
                e.ChapterSide ?? e.Area ?? "", e.EffectiveCheckpoint, e.Category, e.EffectiveCredit }
            .Concat(e.Tags).Concat(e.Sections.Select(s => s.Name)).Concat(e.Rooms));
        return words.All(w => haystack.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public static class JournalSearch
{
    public static List<JournalEntry> Find(IEnumerable<JournalEntry> entries, JournalQuery query) => entries.Where(query.Matches).ToList();

    /// The different values a field has among the strats, sorted, for a filter's choices.
    public static List<string> Values(IEnumerable<JournalEntry> entries, Func<JournalEntry, IEnumerable<string>> field) =>
        entries.SelectMany(field)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// `#@ Category, ARB, Any%` names two categories.
    public static IEnumerable<string> Categories(JournalEntry e) =>
        e.Category.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0);

    public static bool InChapter(JournalEntry e, string areaSid, int side) => e.AreaSid == areaSid && e.Side == side;

    /// Whether a strat starts in or passes through a room (by its console load, room labels and
    /// start position).
    public static bool InRoom(JournalEntry e, string areaSid, int side, string room) =>
        InChapter(e, areaSid, side) && e.Rooms.Contains(room);

    /// A chapter side's strats, nearest first: in the room, then in the room's checkpoint (null
    /// when it isn't known), then the rest of the chapter. Each strat is in one list.
    public static NearbyStrats Nearby(IEnumerable<JournalEntry> entries, string areaSid, int side, string room, string checkpoint)
    {
        var nearby = new NearbyStrats();
        foreach (var e in entries.Where(e => InChapter(e, areaSid, side)))
        {
            if (e.Rooms.Contains(room)) nearby.Room.Add(e);
            else if (checkpoint != null && string.Equals(e.EffectiveCheckpoint, checkpoint, StringComparison.OrdinalIgnoreCase)) nearby.Checkpoint.Add(e);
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
