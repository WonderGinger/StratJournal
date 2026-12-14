using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// Which checkpoint's section each room of a chapter is in, from the map alone. In checkpoint order
/// (the chapter's start first), a checkpoint gets every room reachable from its first room through
/// shared edges, without entering a later checkpoint's first room or a room already taken. Rooms
/// reached only by teleport get none.
public static class CheckpointMap
{
    public readonly record struct Room(string Name, int X, int Y, int Width, int Height)
    {
        /// Whether two rooms share a stretch of edge, which a transition can cross.
        public bool Touches(Room other) =>
            (X + Width == other.X || other.X + other.Width == X) && Overlap(Y, Height, other.Y, other.Height) > 0
            || (Y + Height == other.Y || other.Y + other.Height == Y) && Overlap(X, Width, other.X, other.Width) > 0;

        static int Overlap(int a, int aLength, int b, int bLength) => Math.Min(a + aLength, b + bLength) - Math.Max(a, b);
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
                    if (sections.ContainsKey(next.Name) || later.Contains(next.Name) || !room.Touches(next)) continue;
                    sections[next.Name] = checkpoints[k].Name;
                    queue.Enqueue(next);
                }
            }
        }
        return sections;
    }
}
