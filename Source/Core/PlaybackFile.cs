using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Celeste.Mod.StratJournal;

/// The one file Watch plays, like Frame Checker's experiment.tas, so Studio can keep it open: the
/// strat's lines, line for line, with relative Read paths made absolute. CelesteTAS plays the frames
/// before a breakpoint at its speed and pauses only at the last one, so:
/// - the strat's breakpoints stay and fast-forward to themselves, without forced stops;
/// - each `#@ Speed` line becomes a breakpoint carrying the speed of the stretch above it;
/// - from a section, a `***` before it fast-forwards there, and breakpoints above it go;
/// - a breakpoint at the end carries the last stretch's speed, so it plays to the end.
public static class PlaybackFile
{
    /// Speeds from this up fast-forward, which hides annotations.
    public const float FastSpeed = 5f;

    /// The playback file's lines. insertedLine is the line of the added `***` (later lines are one
    /// further down than in the strat), or -1.
    public static List<string> Build(IReadOnlyList<string> lines, string folder, int fromLine, out int insertedLine)
    {
        var output = new List<string>(lines.Count + 2);
        insertedLine = -1;
        float speed = 1f;
        bool breakpoints = false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (i + 1 == fromLine && fromLine > 1)
            {
                output.Add("***");
                insertedLine = output.Count;
            }
            bool played = fromLine <= 1 || i + 1 >= fromLine;
            string trimmed = lines[i].TrimStart();
            if (Speed(lines[i]) is float next)
            {
                // above the section it only sets the speed the section plays at
                output.Add(played ? Breakpoint(speed) : "");
                (speed, breakpoints) = (next, breakpoints || played);
            }
            else if (trimmed.StartsWith("***"))
            {
                // a forced stop would also override the speeds above it
                output.Add(played ? trimmed.Replace("!", "") : "");
                breakpoints |= played;
            }
            else output.Add(Line(lines[i], folder));
        }
        if (insertedLine > 0 || breakpoints) output.Add(Breakpoint(speed));
        return output;
    }

    /// The speed a `#@ Speed, n` line sets, or null for any other line (or a wrong one).
    public static float? Speed(string line)
    {
        string trimmed = line.TrimStart();
        if (!trimmed.StartsWith('#') || AnnotationLine.Parse(trimmed) is not { Error: null } annotation
            || !annotation.Kind.Equals("Speed", StringComparison.OrdinalIgnoreCase)) return null;
        return SpeedError(annotation, out float speed) == null ? speed : null;
    }

    /// What's wrong with a `#@ Speed` line, or null with its speed.
    public static string SpeedError(AnnotationLine line, out float speed)
    {
        speed = 1f;
        if (line.Args.Count != 1 || line.Options.Count > 0) return "Speed takes one number, like 0.25";
        if (!float.TryParse(line.Args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || speed <= 0 || speed >= FastSpeed)
            return $"Speed \"{line.Args[0]}\" isn't a number above 0 and below {FastSpeed} (faster fast-forwards, hiding annotations)";
        return null;
    }

    static string Breakpoint(float speed) => "***" + speed.ToString(CultureInfo.InvariantCulture);

    /// The strat's line number for a playback file line.
    public static int StratLine(int playbackLine, int insertedLine) =>
        insertedLine > 0 && playbackLine > insertedLine ? playbackLine - 1 : playbackLine;

    static string Line(string line, string folder)
    {
        string trimmed = line.TrimStart();
        if (!trimmed.StartsWith("Read", StringComparison.OrdinalIgnoreCase) || trimmed.Length == 4 || char.IsLetterOrDigit(trimmed[4])) return line;
        var args = TasArgs.Split(trimmed.Substring(4), out string separator, out _);
        if (args == null || args.Count == 0 || Path.IsPathRooted(TasArgs.Unquote(args[0]))) return line;
        // CelesteTAS reads '\' as an escape
        args[0] = "\"" + Path.GetFullPath(Path.Combine(folder, TasArgs.Unquote(args[0]))).Replace('\\', '/') + "\"";
        return "Read" + separator + string.Join(separator, args);
    }
}
