using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

public sealed class AnnotationLine
{
    static readonly Regex OptionRegex = new(@"^([A-Za-z][A-Za-z0-9_]*)\s*=\s*(.*)$", RegexOptions.Singleline);

    public string Kind { get; private set; } = "";
    public List<string> Args { get; } = new();
    public Dictionary<string, string> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Separator { get; private set; } = ", ";
    public string Error { get; private set; }

    public static AnnotationLine Parse(string comment)
    {
        string body = Body(comment);
        if (body == null) return null;
        var line = new AnnotationLine();

        int i = 0;
        while (i < body.Length && char.IsLetterOrDigit(body[i])) i++;
        line.Kind = body.Substring(0, i);
        if (line.Kind.Length == 0) return line;

        var raw = TasArgs.Split(body.Substring(i), out string separator);
        if (raw == null) { line.Error = Mistakes.Unreadable(line.Kind); return line; }
        line.Separator = separator;
        foreach (string arg in raw)
        {
            var option = OptionRegex.Match(arg);
            if (!option.Success) { line.Args.Add(TasArgs.Unquote(arg)); continue; }
            string name = option.Groups[1].Value;
            if (line.Options.ContainsKey(name)) { line.Error = Mistakes.Twice(name); return line; }
            line.Options[name] = TasArgs.Unquote(option.Groups[2].Value.Trim());
        }
        return line;
    }

    public string Joined => string.Join(Separator, Args).Trim();

    public string Shown(int skip = 0) => Shown(string.Join(Separator, Args.Skip(skip)));

    public static string Shown(string text) => text.Replace("\\n", "\n");

    // CelesteTAS strips the '#' already
    static string Body(string comment)
    {
        if (comment == null) return null;
        string text = comment.Trim();
        if (text.StartsWith('#')) text = text.Substring(1).TrimStart();
        return text.StartsWith('@') ? text.Substring(1).Trim() : null;
    }
}
