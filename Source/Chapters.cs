using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Celeste.Mod.StratJournal;

public static class Chapters
{
    // raise when Resolve finds something out differently
    const int ResolveVersion = 4;
    static readonly Dictionary<(string Sid, int Side), Dictionary<string, string>> checkpointsByRoom = new();

    public static bool Resolve(JournalEntry entry)
    {
        bool resolved = entry.Resolved == ResolveVersion;
        bool chapterMissing = entry.LoadsLevel && entry.Chapter == null;
        if (resolved && !chapterMissing) return false;
        entry.Resolved = ResolveVersion;
        (entry.AreaSid, entry.Chapter) = (null, null);
        if (Area(entry) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side]?.MapData is not MapData map) return !resolved;
        entry.AreaSid = area.SID;
        entry.Chapter = Dialog.Clean(area.Name);
        if (entry.StartX is float x && entry.StartY is float y && map.GetAt(new Vector2(x, y)) is LevelData start && !entry.Rooms.Contains(start.Name))
            entry.Rooms.Insert(0, start.Name);
        return true;
    }

    static AreaData Area(JournalEntry entry)
    {
        if (entry.Area == null) return null;
        if (!int.TryParse(entry.Area, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return AreaData.Get(entry.Area);
        return id < AreaData.Areas.Count ? AreaData.Areas[id] : null;
    }

    static List<(string Room, string Name)> Checkpoints(AreaData area, int side)
    {
        var mode = area.Mode[side];
        var english = Dialog.Languages.GetValueOrDefault("english");
        string Name(string key, string otherwise) => english != null && Dialog.Has(key, english) ? Dialog.Clean(key, english) : otherwise;
        var list = new List<(string, string)>();
        if (mode.MapData?.StartLevel()?.Name is string start) list.Add((start, Name("overworld_start", "Start")));
        foreach (var checkpoint in mode.Checkpoints ?? Array.Empty<CheckpointData>())
            list.Add((checkpoint.Level, Name(checkpoint.Name, checkpoint.Level)));
        return list;
    }

    static Dictionary<string, string> CheckpointsByRoom(AreaData area, int side)
    {
        if (checkpointsByRoom.TryGetValue((area.SID, side), out var found)) return found;
        var rooms = area.Mode[side].MapData.Levels
            .Select(l => new CheckpointMap.Room(l.Name, l.Bounds.X, l.Bounds.Y, l.Bounds.Width, l.Bounds.Height, CheckpointMap.Room.Rows(l.Solids)))
            .ToList();
        return checkpointsByRoom[(area.SID, side)] = CheckpointMap.Build(rooms, Checkpoints(area, side));
    }

    public static int ChapterOrder(JournalEntry entry) =>
        entry.AreaSid != null && AreaData.Get(entry.AreaSid) is AreaData area ? area.ID * 3 + entry.Side : int.MaxValue;

    public static int CheckpointOrder(JournalEntry entry)
    {
        if (entry.AreaSid == null || AreaData.Get(entry.AreaSid) is not AreaData area || entry.Side >= area.Mode.Length || area.Mode[entry.Side] == null)
            return int.MaxValue;
        int index = Checkpoints(area, entry.Side).FindIndex(c => string.Equals(c.Name, entry.Checkpoint, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : int.MaxValue;
    }

    public static string CheckpointOf(Session session)
    {
        if (AreaData.Get(session.Area) is not AreaData area || area.Mode[(int)session.Area.Mode]?.MapData == null) return null;
        return CheckpointsByRoom(area, (int)session.Area.Mode).GetValueOrDefault(session.Level);
    }

    public static string ChapterSide(Session session) =>
        $"{Dialog.Clean(AreaData.Get(session.Area).Name)} {JournalEntry.SideLetter((int)session.Area.Mode)}";
}
