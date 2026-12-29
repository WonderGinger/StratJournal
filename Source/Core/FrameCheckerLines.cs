using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

public static class FrameCheckerLines
{
    static readonly Regex Directive = new(@"^(range|until|fail|timeout)\s*:\s*(.*)$", RegexOptions.IgnoreCase);

    public static (string Name, string Value)? Parse(string comment)
    {
        var match = Directive.Match(comment ?? "");
        return match.Success ? (match.Groups[1].Value.ToLowerInvariant(), match.Groups[2].Value.Trim()) : null;
    }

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

    public static int Frames(string target) => InputLine.Parse(target)?.Frames ?? 0;
}
