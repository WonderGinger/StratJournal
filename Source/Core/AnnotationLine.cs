using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// One annotation comment split up: `# @Kind, arg, arg, name=value`. Arguments are split like
/// CelesteTAS command arguments (see TasArgs); an argument that starts with `name=` is an option.
public sealed class AnnotationLine
{
    static readonly Regex OptionRegex = new(@"^([A-Za-z][A-Za-z0-9_]*)\s*=\s*(.*)$", RegexOptions.Singleline);

    public string Kind { get; private set; } = "";
    /// Positional arguments, without quotes.
    public List<string> Args { get; } = new();
    /// name=value options, without quotes; names aren't case-sensitive.
    public Dictionary<string, string> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// The separator the line uses between arguments: ", " or " ".
    public string Separator { get; private set; } = ", ";
    public string Error { get; private set; }

    /// Whether a comment is an annotation: its text, after the '#' (which may be stripped already, as
    /// CelesteTAS does), starts with '@'.
    public static bool IsAnnotation(string comment) => Body(comment) != null;

    /// The annotation in a comment, or null if the comment isn't one.
    public static AnnotationLine Parse(string comment)
    {
        string body = Body(comment);
        if (body == null) return null;
        var line = new AnnotationLine();

        int i = 0;
        while (i < body.Length && char.IsLetterOrDigit(body[i])) i++;
        line.Kind = body.Substring(0, i);
        if (line.Kind.Length == 0) { line.Error = "no kind after # @"; return line; }

        var raw = TasArgs.Split(body.Substring(i), out string separator, out string error);
        if (raw == null) { line.Error = $"{line.Kind}: {error}"; return line; }
        line.Separator = separator;
        foreach (string arg in raw)
        {
            var option = OptionRegex.Match(arg);
            if (!option.Success) { line.Args.Add(TasArgs.Unquote(arg)); continue; }
            string name = option.Groups[1].Value;
            if (line.Options.ContainsKey(name)) { line.Error = $"{name} is given twice"; return line; }
            line.Options[name] = TasArgs.Unquote(option.Groups[2].Value.Trim());
        }
        return line;
    }

    /// The arguments from `skip` on as text to show, its typed `\n`s as line breaks.
    public string Shown(int skip = 0) => Shown(string.Join(Separator, Args.Skip(skip)));

    /// Text to show, its typed `\n`s as line breaks.
    public static string Shown(string text) => text.Replace("\\n", "\n");

    static string Body(string comment)
    {
        if (comment == null) return null;
        string text = comment.Trim();
        if (text.StartsWith('#')) text = text.Substring(1).TrimStart();
        return text.StartsWith('@') ? text.Substring(1).Trim() : null;
    }
}
