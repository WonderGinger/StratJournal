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
    public static Dictionary<string, string> Build(IReadOnlyList<Room> rooms, IReadOnlyList<(string Room, string Name)> checkpoints) =>
        Places(rooms, checkpoints).ToDictionary(p => p.Key, p => p.Value.Checkpoint);

    /// Room name → its checkpoint and its number there, in the order the walk reaches it (1 is the
    /// checkpoint's first room, then rooms touching it, and so on): roughly the order they're played.
    public static Dictionary<string, (string Checkpoint, int Number)> Places(IReadOnlyList<Room> rooms, IReadOnlyList<(string Room, string Name)> checkpoints)
    {
        var byName = new Dictionary<string, Room>();
        foreach (var room in rooms) byName.TryAdd(room.Name, room);
        var places = new Dictionary<string, (string, int)>();
        for (int k = 0; k < checkpoints.Count; k++)
        {
            if (!byName.TryGetValue(checkpoints[k].Room, out var start) || places.ContainsKey(start.Name)) continue;
            var later = checkpoints.Skip(k + 1).Select(c => c.Room).ToHashSet();
            var queue = new Queue<Room>();
            queue.Enqueue(start);
            int number = 0;
            places[start.Name] = (checkpoints[k].Name, ++number);
            while (queue.Count > 0)
            {
                var room = queue.Dequeue();
                foreach (var next in byName.Values)
                {
                    if (places.ContainsKey(next.Name) || later.Contains(next.Name) || !room.Touches(next)) continue;
                    places[next.Name] = (checkpoints[k].Name, ++number);
                    queue.Enqueue(next);
                }
            }
        }
        return places;
    }
}
