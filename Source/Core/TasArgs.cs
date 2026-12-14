using System.Collections.Generic;
using System.Text;

namespace Celeste.Mod.StratJournal;

/// Splits arguments the way CelesteTAS splits command arguments: by commas, or by spaces when the
/// first separator is a space. Double quotes keep separators inside one argument.
public static class TasArgs
{
    /// The raw arguments (quotes kept) of the text after a command or kind name. Null, with an error,
    /// if a quote isn't closed. The separator is ", " or " ".
    public static List<string> Split(string rest, out string separator, out string error)
    {
        separator = ", ";
        error = null;
        var args = new List<string>();
        int i = 0;
        while (i < rest.Length && char.IsWhiteSpace(rest[i])) i++;
        if (i == rest.Length) return args;
        bool commas = rest[i] == ',';
        if (commas) i++;
        else if (i == 0) { error = "put a comma or a space before the arguments"; return null; }
        else separator = " ";

        var arg = new StringBuilder();
        bool quoted = false;
        for (; i < rest.Length; i++)
        {
            char c = rest[i];
            if (quoted)
            {
                if (c == '\\' && i + 1 < rest.Length && rest[i + 1] is '"' or '\\') { arg.Append(c).Append(rest[++i]); continue; }
                if (c == '"') quoted = false;
                arg.Append(c);
                continue;
            }
            if (c == '"') { quoted = true; arg.Append(c); continue; }
            if (commas ? c == ',' : char.IsWhiteSpace(c))
            {
                // runs of spaces are one separator; empty arguments between commas are kept
                if (commas || arg.Length > 0) args.Add(arg.ToString().Trim());
                arg.Clear();
                continue;
            }
            arg.Append(c);
        }
        if (quoted) { error = "a quote isn't closed"; return null; }
        string last = arg.ToString().Trim();
        if (last.Length > 0) args.Add(last);
        return args;
    }

    /// An argument without its quotes: `"a, b"` is `a, b`, and `\"` inside quotes is a quote.
    public static string Unquote(string raw)
    {
        if (raw.IndexOf('"') < 0) return raw;
        var text = new StringBuilder(raw.Length);
        bool quoted = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted && c == '\\' && i + 1 < raw.Length && raw[i + 1] is '"' or '\\') c = raw[++i];
            text.Append(c);
        }
        return text.ToString();
    }
}
