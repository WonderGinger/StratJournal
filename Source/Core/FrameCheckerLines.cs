using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// Frame Checker's directives (`# range: a..b`, `# until:`, `# fail:`, `# timeout:`) that a `#@ Check`
/// marks, shown while the line below them plays: a caption ("tries 10-12f", or the check's own
/// words), or a window drawn in the room.
public sealed class FrameCheckerKind : AnnotationKind
{
    public static readonly FrameCheckerKind Instance = new();
    // shorter than this can't be read
    public const int MinFrames = 30;
    public override string Name => "FrameChecker";
    public override Duration DefaultDuration => Duration.For(MinFrames);
    public override void Read(AnnotationLine line, Annotation a, List<string> errors) { }
}

public static class FrameCheckerLines
{
    static readonly Regex Directive = new(@"^(range|until|fail|timeout)\s*:\s*(.*)$", RegexOptions.IgnoreCase);
    static readonly Regex InputLine = new(@"^(\d+)\s*(?:,(.*))?$");

    /// The directive in a comment's text (after the '#'), or null.
    public static (string Name, string Value)? Parse(string comment)
    {
        var match = Directive.Match(comment ?? "");
        return match.Success ? (match.Groups[1].Value.ToLowerInvariant(), match.Groups[2].Value.Trim()) : null;
    }

    /// The line the directive above line `line` (1-based) applies to: the next line that isn't
    /// blank, a comment or a breakpoint. Null past the end.
    public static (int Line, string Text)? Target(IReadOnlyList<string> lines, int line)
    {
        for (int i = line; i < lines.Count; i++)
        {
            string text = lines[i].Trim();
            if (text.Length == 0 || text[0] == '#' || text.StartsWith("***")) continue;
            return (i + 1, text);
        }
        return null;
    }

    /// An input line's frames, or 0 for a command line.
    public static int Frames(string target)
    {
        var input = InputLine.Match(target);
        return input.Success && int.TryParse(input.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// The caption for a line's directives (without the line's inputs), and how many frames it shows.
    public static (string Text, int Frames) Caption(string target, IReadOnlyList<(string Name, string Value)> directives)
    {
        var input = InputLine.Match(target);
        int frames = Frames(target);
        string timeout = directives.LastOrDefault(d => d.Name == "timeout").Value;
        var clauses = new List<string>();
        foreach (var (name, value) in directives)
        {
            switch (name)
            {
                case "range":
                    clauses.Add(input.Success ? $"tries {value.Replace("..", "-")}f" : $"tries {value}");
                    break;
                case "until":
                    clauses.Add($"until {value}" + (timeout != null ? $" (at most {timeout}f)" : ""));
                    break;
                case "fail":
                    clauses.Add($"fails if {value}");
                    break;
            }
        }
        if (clauses.Count == 0 && timeout != null) clauses.Add($"at most {timeout}f");
        return (string.Join("; ", clauses), Math.Max(frames, FrameCheckerKind.MinFrames));
    }
}
