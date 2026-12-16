using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// Which checkpoint's section each room of a chapter is in, from the map alone. In checkpoint order
/// (the chapter's start first), a checkpoint gets every room reachable from its first room through
/// openings in shared edges, without entering a later checkpoint's first room or a room already
/// taken. Rooms reached only by teleport get none.
public static class CheckpointMap
{
    const int Tile = 8;
    // the game makes 184-high rooms 180, leaving gaps between rooms that join
    const int Gap = 8;

    /// A room's bounds and its solid tiles, a row per line as the map stores them ('0' is air);
    /// with no tiles, every edge is open.
    public readonly record struct Room(string Name, int X, int Y, int Width, int Height, string[] Solids = null)
    {
        public static string[] Rows(string solids) => solids?.Replace("\r", "").Split('\n');

        /// Whether the player can cross from one room into the other: they share a stretch of edge
        /// with air on both sides of it somewhere.
        public bool Opens(Room other)
        {
            if (Near(X + Width, other.X)) return Across(this, other);
            if (Near(other.X + other.Width, X)) return Across(other, this);
            if (Near(Y + Height, other.Y)) return Through(this, other);
            if (Near(other.Y + other.Height, Y)) return Through(other, this);
            return false;
        }

        static bool Near(int a, int b) => Math.Abs(a - b) <= Gap;

        static bool Across(Room left, Room right)
        {
            for (int y = Math.Max(left.Y, right.Y); y < Math.Min(left.Y + left.Height, right.Y + right.Height); y += Tile)
                if (!left.Solid(left.Width / Tile - 1, (y - left.Y) / Tile) && !right.Solid(0, (y - right.Y) / Tile)) return true;
            return false;
        }

        static bool Through(Room top, Room bottom)
        {
            for (int x = Math.Max(top.X, bottom.X); x < Math.Min(top.X + top.Width, bottom.X + bottom.Width); x += Tile)
                if (!top.Solid((x - top.X) / Tile, (top.Height - 1) / Tile) && !bottom.Solid((x - bottom.X) / Tile, 0)) return true;
            return false;
        }

        bool Solid(int column, int row) =>
            Solids != null && row >= 0 && row < Solids.Length && column >= 0 && column < Solids[row].Length && Solids[row][column] != '0';
    }

    /// Room name → checkpoint name. Checkpoints are (first room, name), in order.
    public static Dictionary<string, string> Build(IReadOnlyList<Room> rooms, IReadOnlyList<(string Room, string Name)> checkpoints)
    {
        var byName = new Dictionary<string, Room>();
        foreach (var room in rooms) byName.TryAdd(room.Name, room);
        var sections = new Dictionary<string, string>();
        for (int k = 0; k < checkpoints.Count; k++)
        {
            if (!byName.TryGetValue(checkpoints[k].Room, out var start) || sections.ContainsKey(start.Name)) continue;
            var later = checkpoints.Skip(k + 1).Select(c => c.Room).ToHashSet();
            var queue = new Queue<Room>();
            queue.Enqueue(start);
            sections[start.Name] = checkpoints[k].Name;
            while (queue.Count > 0)
            {
                var room = queue.Dequeue();
                foreach (var next in byName.Values)
                {
                    if (sections.ContainsKey(next.Name) || later.Contains(next.Name) || !room.Opens(next)) continue;
                    sections[next.Name] = checkpoints[k].Name;
                    queue.Enqueue(next);
                }
            }
        }
        return sections;
    }
}
