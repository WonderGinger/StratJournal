using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// How the playback file plays a strat.
/// - Watching from the start (AuthorSpeeds): the strat's breakpoints fast-forward to themselves
///   without forced stops, each `# @Speed` line becomes a breakpoint carrying the speed of the
///   stretch above it, and one at the end carries the last speed, so it plays to the end.
/// - Seeking: a `***` at the target makes CelesteTAS fast-forward there and pause. Without
///   AuthorSpeeds the strat's breakpoints and Speed lines go and the viewer's speed takes over;
///   with them, the target is a forced stop (`***!`) and they apply after it.
/// Either way, a savestate breakpoint (`***S`) before SaveLine lets later seeks skip the setup:
/// CelesteTAS keeps the state while the breakpoint stays on its frame and the inputs above it are
/// unchanged, and doesn't load it while the breakpoint is commented out (`#***S`).
public sealed record PlaybackPlan
{
    public bool AuthorSpeeds { get; init; } = true;
    /// The strat line (from 1) before which the savestate breakpoint goes; 0 for none.
    public int SaveLine { get; init; }
    /// Whether CelesteTAS may load the savestate: not when the target is above it.
    public bool LoadSave { get; init; } = true;
    /// Where a seek stops: before strat line TargetLine (from 1), TargetOffset frames into it
    /// (splitting the line), or at the end when it's past the last line; 0 for no target.
    public int TargetLine { get; init; }
    public int TargetOffset { get; init; }

    /// Playing the strat from its start: really from it, so no savestate is loaded (CelesteTAS
    /// would load the latest valid one); the commented breakpoint keeps it for seeks.
    public static PlaybackPlan FromStart(int saveLine) => new() { SaveLine = saveLine, LoadSave = false };
}

/// The one file Watch plays, like Frame Checker's experiment.tas, so Studio can keep it open: the
/// strat's lines with breakpoints added (see PlaybackPlan), relative Read paths made absolute,
/// timing commands (`RealTime:` and the like) left out.
/// AsStrat reads CelesteTAS's parse of it as the strat's, so mistakes and annotations are the
/// strat's.
public sealed class PlaybackFile
{
    /// Speeds from this up fast-forward, which hides annotations.
    public const float FastSpeed = 5f;
    // a breakpoint's forced stop and savestate marks: `***[!][S][speed]`
    static readonly Regex AuthorBreakpoint = new(@"^\*\*\*!?[Ss]?");
    // CelesteTAS's timing commands: a file with one isn't a draft
    static readonly Regex TimeCommand = new(@"^(Midway)?(File|Chapter|Real)Time\b", RegexOptions.IgnoreCase);

    /// The strat it plays, by its path.
    public string Strat { get; }
    /// The strat's lines as they play: as written when it was built, or a variation's.
    public TasScan Scan { get; }
    public IReadOnlyList<string> Lines { get; }

    readonly string path;
    // the strat line (from 1) of each line, or 0 for a line added here
    readonly int[] stratLines;
    // the input line cut at a seek's target: its first frame and all its frames, or (-1, 0)
    readonly (int Frame, int Frames) cut;

    PlaybackFile(string strat, TasScan scan, string path, List<string> lines, int[] stratLines, (int, int) cut) =>
        (Strat, Scan, this.path, Lines, this.stratLines, this.cut) = (strat, scan, path, lines, stratLines, cut);

    /// The strat line (from 1) of a line of this file (from 1), or 0 for a line added here.
    public int StratLine(int line) => line >= 1 && line <= stratLines.Length ? stratLines[line - 1] : 0;

    /// CelesteTAS's parse of this file as one of the strat: comments at the strat's lines (those of
    /// files it Reads as they are), a cut input line at its whole length, and the strat's lines as
    /// they play, whatever its file holds by now.
    public TasParse AsStrat(TasParse parse)
    {
        var comments = new List<TasComment>(parse.Comments.Count);
        foreach (var c in parse.Comments)
        {
            if (!Same(c.File, path)) comments.Add(c);
            else if (StratLine(c.Line) is > 0 and var line) comments.Add(c with { File = Strat, Line = line });
        }
        return new TasParse(comments, parse.Frames,
            frame => frame == cut.Frame ? cut.Frames : parse.LineLength(frame),
            file => Same(file, Strat) ? Scan.Lines : parse.FileLines(file));
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// The playback file at `path` for a strat, from its scan (or a variation's).
    public static PlaybackFile Build(string strat, TasScan scan, string path, PlaybackPlan plan)
    {
        var lines = scan.Lines;
        string folder = Path.GetDirectoryName(Path.GetFullPath(strat));
        var cut = (-1, 0);
        var output = new List<string>(lines.Length + 4);
        var map = new List<int>(lines.Length + 4);
        void Add(string line, int strat) { output.Add(line); map.Add(strat); }

        // the speed in force, and the one of the frames above the current line (Speed lines just
        // above an input line start the stretch below it)
        float speed = 1f, above = 1f;
        bool breakpoints = false;
        // one of the author's since the last input: a speed's on the same frame would take its place,
        // and the frames above would play instead of fast-forwarding
        bool authors = false;
        bool seeking = plan.TargetLine > 0;
        // with the author's speeds after it, the target is a forced stop: otherwise only the last
        // breakpoint stops, and the speeds above it would slow the fast-forward
        string stop = plan.AuthorSpeeds ? "***!" : "***";
        for (int i = 0; i < lines.Length; i++)
        {
            int number = i + 1;
            if (number == plan.SaveLine)
            {
                // from the start it carries the speed of the frames above it; seeking, it fast-forwards
                string save = "***S" + (plan.AuthorSpeeds ? Format(above) : "");
                Add(plan.LoadSave ? save : "#" + save, 0);
                breakpoints = true;
            }
            bool split = seeking && number == plan.TargetLine && plan.TargetOffset > 0 && Split(lines[i], plan.TargetOffset, out _, out _);
            if (seeking && number == plan.TargetLine && !split) Add(stop, 0);

            string trimmed = lines[i].TrimStart();
            // the author's breakpoints, but none up to a seek's target (fast-forwarded anyway, and
            // two on one frame would be one)
            bool author = plan.AuthorSpeeds && !(seeking && number <= plan.TargetLine);
            if (Speed(lines[i]) is float next)
            {
                if (author && !authors) { Add(Breakpoint(speed), number); breakpoints = true; }
                else Add("", number);
                speed = next;
            }
            else if (trimmed.StartsWith("***"))
            {
                // a forced stop would also override the speeds above it, and the savestates are
                // the journal's (one of the author's would be loaded on every start)
                if (author) { Add(AuthorBreakpoint.Replace(trimmed, "***"), number); breakpoints = authors = true; }
                else Add("", number);
            }
            else if (split)
            {
                Split(lines[i], plan.TargetOffset, out string before, out string after);
                Add(before, number);
                Add(stop, 0);
                Add(after, number);
                foreach (var input in scan.InputLines)
                    if (input.Line == number) cut = (input.Frame, input.Frames);
            }
            // with a timing command CelesteTAS ends the run at the file's end instead of pausing
            // there, and writes the time into this file
            else if (TimeCommand.IsMatch(trimmed)) Add("", number);
            else Add(Line(lines[i], folder), number);
            if (trimmed.Length > 0 && trimmed[0] != '#' && !trimmed.StartsWith("***")) (above, authors) = (speed, false);
        }
        if (seeking && plan.TargetLine > lines.Length) Add("***", 0);
        else if (plan.AuthorSpeeds && breakpoints) Add(Breakpoint(speed), 0);
        return new PlaybackFile(strat, scan, path, output, map.ToArray(), cut);
    }

    /// An input line cut `offset` frames in, when it has more frames than that.
    static bool Split(string line, int offset, out string before, out string after)
    {
        (before, after) = (null, null);
        if (InputLine.Parse(line) is not { } input || offset >= input.Frames) return false;
        before = (input with { Frames = offset }).ToString();
        after = (input with { Frames = input.Frames - offset }).ToString();
        return true;
    }

    /// The speed a `# @Speed, n` line sets, or null for any other line (or a wrong one).
    public static float? Speed(string line)
    {
        string trimmed = line.TrimStart();
        if (!trimmed.StartsWith('#') || AnnotationLine.Parse(trimmed) is not { Error: null } annotation
            || !annotation.Kind.Equals("Speed", StringComparison.OrdinalIgnoreCase)) return null;
        return SpeedError(annotation, out float speed) == null ? speed : null;
    }

    /// Whether a strat has `# @Speed` or `# @Pause` lines: timing of its author's.
    public static bool HasTiming(IReadOnlyList<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith('#') && AnnotationLine.Parse(trimmed) is { Error: null } a
                && (a.Kind.Equals("Speed", StringComparison.OrdinalIgnoreCase) || a.Kind.Equals("Pause", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    /// What's wrong with a `# @Speed` line, or null with its speed.
    public static string SpeedError(AnnotationLine line, out float speed)
    {
        speed = 1f;
        if (line.Args.Count != 1 || line.Options.Count > 0) return "Speed takes one number, like 0.25";
        if (!float.TryParse(line.Args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || speed <= 0 || speed >= FastSpeed)
            return $"Speed \"{line.Args[0]}\" isn't a number above 0 and below {FastSpeed} (faster fast-forwards, hiding annotations)";
        return null;
    }

    static string Format(float speed) => speed.ToString(CultureInfo.InvariantCulture);
    static string Breakpoint(float speed) => "***" + Format(speed);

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

/// Where seeks land in a strat, from its own scan. Frames count those played: seeking to frame n
/// pauses with n frames played, the last of them on screen.
public static class Seeking
{
    /// Whether the strat's frames here are CelesteTAS's: not with Read, Repeat or Play.
    public static bool CanSeek(TasScan scan) => !scan.HasIncludes && scan.TotalFrames > 0;

    /// The strat line holding the frame to play after `played` frames, and how far into it; past
    /// the last input, the line after the file's last.
    public static (int Line, int Offset) Locate(TasScan scan, int played)
    {
        foreach (var (frame, line, frames) in scan.InputLines)
            if (played < frame + frames) return (line, Math.Max(0, played - frame));
        return (scan.Lines.Length + 1, 0);
    }

    /// Where the savestate goes: the input line the strat's first annotation shows on (the setup
    /// is done by then), or (0, 0) when there's none after the first frame.
    public static (int Line, int Frame) SavePoint(TasScan scan)
    {
        foreach (var c in scan.Comments)
        {
            if (c.Frame <= 0 || c.Frame >= scan.TotalFrames) continue;
            if (AnnotationLine.Parse(c.Text) is not { } a || AnnotationKinds.Header.Contains(a.Kind)) continue;
            foreach (var (frame, line, _) in scan.InputLines)
                if (frame == c.Frame) return (line, frame);
        }
        return (0, 0);
    }

    /// The playback plan for a seek to `played` frames, from the strat's scan, with the author's
    /// speeds after it or without.
    public static PlaybackPlan Plan(TasScan scan, int played, bool authorSpeeds = false)
    {
        var (saveLine, saveFrame) = SavePoint(scan);
        var (line, offset) = Locate(scan, played);
        return new PlaybackPlan
        {
            // not at its own frame: two breakpoints on one frame are one, and a state loaded there
            // is already past the target's
            AuthorSpeeds = authorSpeeds, SaveLine = saveLine, LoadSave = saveFrame < played,
            TargetLine = line, TargetOffset = offset,
        };
    }
}
