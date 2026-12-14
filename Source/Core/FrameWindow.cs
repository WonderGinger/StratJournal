using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// How a value of a range did in a Frame Checker export.
public enum WindowState : byte
{
    /// A trial with this value and the strat's values on every other range is in the export.
    Works,
    /// Only trials that also changed another range have this value.
    WithOtherInputs,
    /// No trial with this value is in the export.
    NotInResults,
}

/// One range's values and how each did, for `#@ Check, window`.
public sealed class FrameWindow
{
    public int Start { get; init; }
    public int End { get; init; }
    /// The strat's own value: the frames of its input line.
    public int Own { get; init; }
    /// One per value from Start to End.
    public WindowState[] States { get; init; }
    /// Per value, where Madeline was when its line ended with the strat's own values on the ranges
    /// before it (later ranges can't move it); null when no trial played that.
    public (float X, float Y)?[] Ends { get; init; }

    public WindowState StateOf(int value) => States[value - Start];

    /// The values that work, as "13-14" or "1, 3-4"; empty when none do.
    public string Works() => Works(States, Start);

    static string Works(WindowState[] states, int start)
    {
        var parts = new List<string>();
        for (int i = 0; i < states.Length; i++)
        {
            if (states[i] != WindowState.Works) continue;
            int last = i;
            while (last + 1 < states.Length && states[last + 1] == WindowState.Works) last++;
            parts.Add(last == i ? $"{start + i}" : $"{start + i}-{start + last}");
            i = last;
        }
        return string.Join(", ", parts);
    }

    /// Range `range` (0-based) of a run, with the strat's value on each range in `own`.
    public static FrameWindow Of(FrameCheckerRun run, int range, IReadOnlyList<int> own)
    {
        var (start, end, _) = run.Ranges()[range];
        if (end < start) (start, end) = (end, start);
        var states = Enumerable.Repeat(WindowState.NotInResults, end - start + 1).ToArray();
        var ends = new (float X, float Y)?[end - start + 1];
        bool Own(int variable, int value) => variable < own.Count && own[variable] == value;
        // each trial's value on every range
        foreach (var trial in run.Blocks.Where(b => b.Variable < run.Columns).GroupBy(b => b.Trial))
        {
            var blocks = trial.ToDictionary(b => b.Variable);
            if (!blocks.TryGetValue(range, out var block) || block.Value < start || block.Value > end) continue;
            int i = block.Value - start;
            if (blocks.All(pair => pair.Key >= range || Own(pair.Key, pair.Value.Value))) ends[i] ??= (block.X, block.Y);
            bool rest = blocks.All(pair => pair.Key == range || Own(pair.Key, pair.Value.Value));
            if (rest) states[i] = WindowState.Works;
            else if (states[i] == WindowState.NotInResults) states[i] = WindowState.WithOtherInputs;
        }
        return new FrameWindow
        {
            Start = start, End = end, Own = own[range], States = states, Ends = ends,
        };
    }
}
