using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// A `# range: a..b` line in a TAS: its values, the keys (or command) of the line it applies to,
/// and its line number.
public readonly record struct TasRange(int Start, int End, string Keys, int Line);

/// One row of a Frame Checker export: a trial's state when one block ended. Block n ends after the
/// n-th ranged line; the last block is the end of the experiment.
public readonly record struct TrialBlock(int Trial, int Variable, int Start, int End, int Value, string Input,
    float X, float Y, float SpeedX, float SpeedY, int State, int Frames);

/// A Frame Checker export (experiment.csv): its chapter, how many ranged lines it varied, and every
/// trial's blocks.
public sealed class FrameCheckerRun
{
    static readonly Regex RangeValues = new(@"^(-?\d+)\s*\.\.\s*(-?\d+)$");

    public string AreaSid { get; private set; } = "";
    public int AreaMode { get; private set; }
    public int Columns { get; private set; }
    public List<TrialBlock> Blocks { get; } = new();
    public int Trials => Blocks.Select(b => b.Trial).Distinct().Count();

    /// The ranges the run varied, in order, as its rows give them.
    public List<(int Start, int End, string Input)> Ranges() =>
        Blocks.Where(b => b.Variable < Columns).GroupBy(b => b.Variable).OrderBy(g => g.Key)
            .Select(g => (g.First().Start, g.First().End, g.First().Input)).ToList();

    /// Reads an export; null with an error when it isn't one.
    public static FrameCheckerRun Parse(string csv, out string error)
    {
        error = null;
        var run = new FrameCheckerRun();
        var lines = csv.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0 || !lines[0].StartsWith("# FrameChecker Export")) { error = "not a Frame Checker export"; return null; }
        int at = 0;
        for (; at < lines.Count && lines[at].StartsWith('#'); at++)
        {
            string[] pair = lines[at].TrimStart('#', ' ').Split('=', 2);
            if (pair.Length < 2) continue;
            switch (pair[0].Trim())
            {
                case "AreaSID": run.AreaSid = pair[1].Trim(); break;
                case "AreaMode": run.AreaMode = Int(pair[1]); break;
                case "NumColumns": run.Columns = Int(pair[1]); break;
            }
        }
        if (at >= lines.Count) { error = "no rows"; return null; }
        var header = Cells(lines[at++]);
        int Column(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        string[] names = { "TrialID", "VariableIndex", "StartValue", "EndValue", "Value", "InputString", "X", "Y", "SpeedX", "SpeedY", "State", "Frames" };
        int[] columns = names.Select(Column).ToArray();
        if (columns.Any(c => c < 0)) { error = "its columns aren't Frame Checker's"; return null; }
        for (; at < lines.Count; at++)
        {
            var cells = Cells(lines[at]);
            if (cells.Count < header.Count) { error = $"row {at + 1} is short"; return null; }
            string Cell(int i) => cells[columns[i]];
            run.Blocks.Add(new TrialBlock(Int(Cell(0)), Int(Cell(1)), Int(Cell(2)), Int(Cell(3)), Int(Cell(4)), Cell(5),
                Float(Cell(6)), Float(Cell(7)), Float(Cell(8)), Float(Cell(9)), Int(Cell(10)), Int(Cell(11))));
        }
        return run;
    }

    /// The `# range:` lines of a TAS, in order (`##` lines are switched off).
    public static List<TasRange> RangesIn(IReadOnlyList<string> lines)
    {
        var ranges = new List<TasRange>();
        for (int i = 0; i < lines.Count; i++)
        {
            string text = lines[i].Trim();
            if (!text.StartsWith('#') || text.StartsWith("##")) continue;
            if (FrameCheckerLines.Parse(text.Substring(1).Trim()) is not { Name: "range" } directive) continue;
            var values = RangeValues.Match(directive.Value);
            if (!values.Success || FrameCheckerLines.Target(lines, i + 1) is not { } target) continue;
            ranges.Add(new TasRange(Int(values.Groups[1].Value), Int(values.Groups[2].Value), Keys(target.Text), i + 1));
        }
        return ranges;
    }

    /// Why this run doesn't belong to a TAS with these ranges, or null when it does: the same
    /// number of ranges, each with the same values and keys.
    public string Mismatch(IReadOnlyList<TasRange> ranges)
    {
        var mine = Ranges();
        if (mine.Count != ranges.Count) return $"it varied {mine.Count} lines, the strat has {ranges.Count} ranges";
        for (int i = 0; i < mine.Count; i++)
        {
            var (start, end, input) = mine[i];
            if (start != ranges[i].Start || end != ranges[i].End) return $"range {i + 1} is {start}..{end} there, {ranges[i].Start}..{ranges[i].End} in the strat";
            if (!string.Equals(input.Replace(" ", ""), ranges[i].Keys, StringComparison.OrdinalIgnoreCase))
                return $"range {i + 1} is on \"{input}\" there, \"{ranges[i].Keys}\" in the strat";
        }
        return null;
    }

    // an input line's keys without spaces ("R,D"), or a command line as it is
    static string Keys(string line)
    {
        int comma = line.IndexOf(',');
        return char.IsDigit(line[0]) ? (comma < 0 ? "" : line.Substring(comma + 1).Replace(" ", "")) : line;
    }

    static List<string> Cells(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }

    static int Int(string text) => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
    static float Float(string text) => float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0;
}
