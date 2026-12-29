using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// The one file Watch plays, so Studio can keep it open: the strat's lines, with breakpoints for its speeds, a savestate and a seek.
public sealed class PlaybackFile
{
    /// CelesteTAS counts speeds from this up as fast-forwarding, which hides annotations.
    public const float FastSpeed = 5f;
    static readonly Regex BreakpointMarks = new(@"^\*\*\*!?[Ss]?");
    static readonly Regex TimeCommand = new(@"^(Midway)?(File|Chapter|Real)Time\b", RegexOptions.IgnoreCase);

    public string Strat { get; }
    /// The strat's lines as they play: as written, or a variation's.
    public TasScan Scan { get; }
    public IReadOnlyList<string> Lines => lines;

    readonly string path;
    readonly List<string> lines = new();
    // the strat's line (from 1) for each of ours, or 0 for one added here
    readonly List<int> stratLines = new();

    readonly bool authorSpeeds;
    readonly (int Line, int Offset) target;
    (int Frame, int Frames) cutLine = (-1, 0);
    float speed = 1f, speedAbove = 1f;
    bool anyBreakpoint, authorsBreakpointHere;

    public static PlaybackFile FromStart(string strat, TasScan scan, string path) => new(strat, scan, path, null, authorSpeeds: true);

    /// Fast-forwards to `frame` and pauses there.
    public static PlaybackFile ToFrame(string strat, TasScan scan, string path, int frame, bool authorSpeeds) => new(strat, scan, path, frame, authorSpeeds);

    PlaybackFile(string strat, TasScan scan, string path, int? seekTo, bool authorSpeeds)
    {
        (Strat, Scan, this.path, this.authorSpeeds) = (strat, scan, path, authorSpeeds);
        if (seekTo is int frame) target = Seeking.Locate(scan, frame);
        var (saveLine, saveFrame) = Seeking.SavePoint(scan);
        for (int number = 1; number <= scan.Lines.Length; number++)
        {
            if (number == saveLine) AddSavestate(loads: saveFrame < seekTo);
            if (number == target.Line && target.Offset == 0) Add(Stop);
            AddStratLine(number, scan.Lines[number - 1]);
        }
        if (target.Line > scan.Lines.Length) Add("***");
        else if (authorSpeeds && anyBreakpoint) Add(Breakpoint(speed));
    }

    void Add(string line, int stratLine = 0)
    {
        lines.Add(line);
        stratLines.Add(stratLine);
    }

    // without the '!' only the last breakpoint stops, and the author's come after it
    string Stop => authorSpeeds ? "***!" : "***";

    // commented out, CelesteTAS keeps the savestate without loading it
    void AddSavestate(bool loads)
    {
        Add((loads ? "" : "#") + "***S" + (authorSpeeds ? Format(speedAbove) : ""));
        anyBreakpoint = true;
    }

    void AddStratLine(int number, string line)
    {
        string text = line.TrimStart();
        bool keepsSpeeds = authorSpeeds && number > target.Line;
        if (Speed(line) is float next)
        {
            // two breakpoints on one frame would be one
            bool adds = keepsSpeeds && !authorsBreakpointHere;
            Add(adds ? Breakpoint(speed) : "", number);
            anyBreakpoint |= adds;
            speed = next;
        }
        else if (text.StartsWith("***"))
        {
            Add(keepsSpeeds ? BreakpointMarks.Replace(text, "***") : "", number);
            anyBreakpoint |= keepsSpeeds;
            authorsBreakpointHere |= keepsSpeeds;
        }
        else if (number == target.Line && target.Offset > 0) AddCut(number, line);
        // CelesteTAS would write the time into this file, and end the run instead of pausing
        else if (TimeCommand.IsMatch(text)) Add("", number);
        else Add(WithFullPath(line), number);

        bool inputOrCommand = text.Length > 0 && text[0] != '#' && !text.StartsWith("***");
        if (inputOrCommand) (speedAbove, authorsBreakpointHere) = (speed, false);
    }

    void AddCut(int number, string line)
    {
        var input = InputLine.Parse(line)!.Value;
        Add((input with { Frames = target.Offset }).ToString(), number);
        Add(Stop);
        Add((input with { Frames = input.Frames - target.Offset }).ToString(), number);
        cutLine = (Scan.InputLines.First(l => l.Line == number).Frame, input.Frames);
    }

    /// The strat line (from 1) of a line of this file (from 1), or 0 for a line added here.
    public int StratLine(int line) => line >= 1 && line <= stratLines.Count ? stratLines[line - 1] : 0;

    /// CelesteTAS's parse of this file, as if it had read the strat.
    public TasParse AsStrat(TasParse parse)
    {
        var comments = parse.Comments
            .Select(c => JournalSources.SamePath(c.File, path) ? c with { File = Strat, Line = StratLine(c.Line) } : c)
            .Where(c => c.Line > 0).ToList();
        return new TasParse(comments, parse.Frames,
            frame => frame == cutLine.Frame ? cutLine.Frames : parse.LineLength(frame),
            file => JournalSources.SamePath(file, Strat) ? Scan.Lines : parse.FileLines(file));
    }

    static AnnotationReading Read(string line) => line.TrimStart().StartsWith('#') ? AnnotationKinds.Read(line) : null;

    /// The speed a `# @Speed, n` line sets, or null for any other line.
    public static float? Speed(string line) => (Read(line) as SpeedReading)?.Speed;

    public static bool HasTiming(IReadOnlyList<string> lines) => lines.Any(l => Read(l) is SpeedReading or PauseReading);

    static string Format(float speed) => speed.ToString(CultureInfo.InvariantCulture);
    static string Breakpoint(float speed) => "***" + Format(speed);

    // a Read command's file is relative to the strat
    string WithFullPath(string line)
    {
        string text = line.TrimStart();
        if (!text.StartsWith("Read", StringComparison.OrdinalIgnoreCase) || text.Length == 4 || char.IsLetterOrDigit(text[4])) return line;
        var args = TasArgs.Split(text.Substring(4), out string separator);
        if (args == null || args.Count == 0 || Path.IsPathRooted(TasArgs.Unquote(args[0]))) return line;
        string full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Strat))!, TasArgs.Unquote(args[0])));
        // CelesteTAS reads '\' as an escape
        args[0] = "\"" + full.Replace('\\', '/') + "\"";
        return "Read" + separator + string.Join(separator, args);
    }
}

/// Frames count those played: a seek to frame n pauses with n frames played.
public static class Seeking
{
    /// Whether the frames counted here are CelesteTAS's: not with Read, Repeat or Play.
    public static bool CanSeek(TasScan scan) => !scan.HasIncludes && scan.TotalFrames > 0;

    /// The line holding the frame to play after `played` frames, and how far into it; past the last, the line after the file.
    public static (int Line, int Offset) Locate(TasScan scan, int played)
    {
        foreach (var (frame, line, frames) in scan.InputLines)
            if (played < frame + frames) return (line, Math.Max(0, played - frame));
        return (scan.Lines.Length + 1, 0);
    }

    /// Where the first annotation shows, so the setup is over: its input line and frame, or (0, 0) when there's none.
    public static (int Line, int Frame) SavePoint(TasScan scan)
    {
        if (!CanSeek(scan)) return (0, 0);
        var frames = scan.Comments
            .Where(c => c.Frame > 0 && c.Frame < scan.TotalFrames && AnnotationKinds.Read(c.Text) is not (null or StratReading or WrongReading))
            .Select(c => c.Frame).ToList();
        if (frames.Count == 0) return (0, 0);
        return (scan.InputLines.First(l => l.Frame == frames[0]).Line, frames[0]);
    }
}
