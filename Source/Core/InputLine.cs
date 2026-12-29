using System.Globalization;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

public readonly record struct InputLine(string Indent, int Frames, string Rest)
{
    static readonly Regex Pattern = new(@"^(\s*)(\d+)(\s*(?:,.*)?)$");

    public static InputLine? Parse(string line)
    {
        var match = Pattern.Match(line);
        return match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int frames)
            ? new InputLine(match.Groups[1].Value, frames, match.Groups[3].Value) : null;
    }

    public override string ToString() => Indent + Frames.ToString(CultureInfo.InvariantCulture) + Rest;
}
