using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// Frame Checker's experiment_durations.csv: for each trial, the frames each varied input line
/// took (the ones under its `# range:` and `# until:` lines), by the line's number in the TAS.
/// With it, every trial can be played as Frame Checker played it: a variation of the strat.
public sealed class FrameCheckerDurations
{
    public const string FileName = "experiment_durations.csv";

    /// The varied lines (from 1), in the file's column order.
    public int[] Lines { get; private set; }
    /// Each trial's frames, one per line in Lines, by trial id.
    public Dictionary<int, int[]> Trials { get; } = new();

    /// Reads the file; null with an error when it isn't one.
    public static FrameCheckerDurations Parse(string csv, out string error)
    {
        error = null;
        var rows = csv.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Split(',')).ToList();
        if (rows.Count < 2 || rows[0][0].Trim() != "TrialID") { error = "not a Frame Checker durations file"; return null; }
        var durations = new FrameCheckerDurations();
        var lines = new int[rows[0].Length - 1];
        for (int i = 0; i < lines.Length; i++)
            if (!Int(rows[0][i + 1], out lines[i]) || lines[i] < 1) { error = $"column {i + 2} isn't a line number"; return null; }
        durations.Lines = lines;
        for (int r = 1; r < rows.Count; r++)
        {
            var cells = rows[r];
            if (cells.Length != lines.Length + 1 || !Int(cells[0], out int trial)) { error = $"row {r + 1} isn't a trial"; return null; }
            var frames = new int[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                if (!Int(cells[i + 1], out frames[i]) || frames[i] < 0) { error = $"row {r + 1} has a duration that isn't a number"; return null; }
            if (!durations.Trials.TryAdd(trial, frames)) { error = $"trial {trial} is there twice"; return null; }
        }
        return durations;
    }

    /// Why these durations don't belong to a strat with these lines and results, or null when they
    /// do: results that fit the strat, the same varied lines, the same trials, and each trial's
    /// range frames its values there.
    public string Mismatch(IReadOnlyList<string> lines, FrameCheckerRun run)
    {
        if (run.Mismatch(FrameCheckerRun.RangesIn(lines)) is { } results) return $"{JournalIndex.ResultsFile} doesn't fit: {results}";
        var varied = VariedLines(lines);
        if (!varied.SetEquals(Lines))
            return $"its lines ({string.Join(", ", Lines)}) aren't the strat's range and until lines ({string.Join(", ", varied.OrderBy(l => l))})";
        if (!run.Trials.Select(t => t.Id).ToHashSet().SetEquals(Trials.Keys)) return $"it has {Trials.Count} trials, {JournalIndex.ResultsFile} has {run.Trials.Count}";
        var ranges = RangeLines(lines);
        for (int range = 0; range < ranges.Count; range++)
        {
            int column = Array.IndexOf(Lines, ranges[range]);
            // a range on a command has no frames
            if (column < 0) return $"line {ranges[range]} isn't an input line";
            foreach (var trial in run.Trials)
                if (Trials[trial.Id][column] != trial.Ends[range].Value)
                    return $"trial {trial.Id} has {Trials[trial.Id][column]} frames on line {ranges[range]}, {JournalIndex.ResultsFile} has {trial.Ends[range].Value}";
        }
        return null;
    }

    /// The strat's lines played as a trial: each varied line with the trial's frames.
    public string[] Apply(IReadOnlyList<string> lines, int trial)
    {
        var varied = lines.ToArray();
        var frames = Trials[trial];
        for (int i = 0; i < Lines.Length; i++)
            if (Lines[i] <= varied.Length && InputLine.Parse(varied[Lines[i] - 1]) is { } input)
                varied[Lines[i] - 1] = (input with { Frames = frames[i] }).ToString();
        return varied;
    }

    /// The input lines (from 1) under the strat's `# range:` lines, in order.
    public static List<int> RangeLines(IReadOnlyList<string> lines) =>
        FrameCheckerRun.RangesIn(lines).Select(r => FrameCheckerLines.Target(lines, r.Line)?.Line ?? 0).ToList();

    // the input lines under `# range:` and `# until:` lines (`##` lines are switched off), 0 frames
    // long included: a trial may play a line that way
    static HashSet<int> VariedLines(IReadOnlyList<string> lines)
    {
        var varied = new HashSet<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            string text = lines[i].Trim();
            if (!text.StartsWith('#') || text.StartsWith("##")) continue;
            if (FrameCheckerLines.Parse(text.Substring(1).Trim()) is not { Name: "range" or "until" }) continue;
            if (FrameCheckerLines.Target(lines, i + 1) is { } target && InputLine.Parse(target.Text) != null) varied.Add(target.Line);
        }
        return varied;
    }

    static bool Int(string text, out int n) => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
}
