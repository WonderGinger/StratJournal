using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// The strats as the book lists them: chapter sides in the game's order, then their checkpoints in
/// order, then their rooms by number on the map, each room with its strats.
public static class JournalRooms
{
    /// chapterOrder and checkpointOrder place a strat (int.MaxValue when unknown).
    public static List<ChapterRooms> Group(IEnumerable<JournalEntry> entries, Func<JournalEntry, int> chapterOrder, Func<JournalEntry, int> checkpointOrder)
    {
        return entries
            .GroupBy(e => e.ChapterSide ?? "")
            .OrderBy(g => g.Min(chapterOrder))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(chapter => new ChapterRooms(chapter.Key, chapter
                .GroupBy(Checkpoint, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Min(checkpointOrder))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(checkpoint => new CheckpointRooms(checkpoint.Key, checkpoint
                    .GroupBy(Room)
                    .OrderBy(g => g.First().RoomNumber > 0 ? g.First().RoomNumber : int.MaxValue)
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(room => new RoomStrats(room.Key, room.First().RoomNumber, room
                        .OrderBy(e => e.Named ? 0 : 1)
                        .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                        .ToList()))
                    .ToList()))
                .ToList()))
            .ToList();
    }

    /// The checkpoint its room is in on the map, else the one it names or is suggested.
    public static string Checkpoint(JournalEntry e) => e.RoomCheckpoint ?? e.EffectiveCheckpoint;

    /// Its own room, else the first it goes through.
    public static string Room(JournalEntry e) => e.StratRoom ?? e.Rooms.FirstOrDefault() ?? "";

    /// What to call each of a room's strats: its name, else its categories and tags, else its
    /// authors, else "Strat 1", "Strat 2". Repeats get a number.
    public static List<string> Labels(IReadOnlyList<JournalEntry> strats)
    {
        var labels = new List<string>();
        for (int i = 0; i < strats.Count; i++)
        {
            var e = strats[i];
            var kinds = JournalSearch.Categories(e).Concat(e.Tags).ToList();
            labels.Add(e.Named ? e.Name
                : kinds.Count > 0 ? string.Join(", ", kinds)
                : e.EffectiveCredits.Count > 0 ? string.Join(", ", e.EffectiveCredits)
                : $"Strat {i + 1}");
        }
        foreach (var same in labels.Select((label, i) => (label, i)).GroupBy(x => x.label, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            int n = 0;
            foreach (var (label, i) in same) labels[i] = $"{label} ({++n})";
        }
        return labels;
    }
}

public sealed record ChapterRooms(string Chapter, List<CheckpointRooms> Checkpoints);
public sealed record CheckpointRooms(string Checkpoint, List<RoomStrats> Rooms);
/// Number: the room's place in its checkpoint on the map, 0 when unknown.
public sealed record RoomStrats(string Room, int Number, List<JournalEntry> Strats);
