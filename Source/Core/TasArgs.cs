using System.Collections.Generic;
using System.Text;

namespace Celeste.Mod.StratJournal;

public static class TasArgs
{
    public static List<string> Split(string rest, out string separator)
    {
        separator = ", ";
        var args = new List<string>();
        int i = 0;
        while (i < rest.Length && char.IsWhiteSpace(rest[i])) i++;
        if (i == rest.Length) return args;
        bool commas = rest[i] == ',';
        if (commas) i++;
        else if (i == 0) return null;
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
                if (commas || arg.Length > 0) args.Add(arg.ToString().Trim());
                arg.Clear();
                continue;
            }
            arg.Append(c);
        }
        if (quoted) return null;
        string last = arg.ToString().Trim();
        if (last.Length > 0) args.Add(last);
        return args;
    }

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
