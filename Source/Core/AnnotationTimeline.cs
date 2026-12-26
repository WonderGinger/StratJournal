using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Celeste.Mod.StratJournal;

/// A comment in a TAS: the frame of the input line below it (as CelesteTAS attaches comments), where
/// it is, and its text after the '#'.
public readonly record struct TasComment(int Frame, string File, int Line, string Text);

/// A parse of a TAS: its comments in file order, its frames, the frames of the input line that
/// starts on a frame (0 for none), and the lines of a file it reads (null when it can't be read).
public sealed record TasParse(IReadOnlyList<TasComment> Comments, int Frames, Func<int, int> LineLength,
    Func<string, IReadOnlyList<string>> FileLines);

/// `# @Section, name`: titles the part of the strat from its frame to the next section. (CelesteTAS
/// labels aren't used for this: commented-out commands such as `#Invoke …` are labels too.)
public readonly record struct Section(int Frame, string Name);

/// `# @Pause, seconds[, text]`: playback stops before the frame of the line below it for that long.
public readonly record struct Pause(int Frame, float Seconds, string Text, string File, int Line);

public readonly record struct AnnotationError(string File, int Line, string Message)
{
    string Place => $"{Path.GetFileName(File)}{(Line > 0 ? $" line {Line}" : "")}:";

    public override string ToString() => $"{Place} {Message}";

    /// Where it is, then the message below it, indented, in lines of at most this many characters.
    public string InLines(int width)
    {
        var text = new StringBuilder(Place);
        int length = width;
        foreach (string word in Message.Split(' '))
        {
            bool fits = length + 1 + word.Length <= width;
            text.Append(fits ? " " : "\n  ").Append(word);
            length = (fits ? length + 1 : 2) + word.Length;
        }
        return text.ToString();
    }
}

/// A TAS's annotations with the frames each shows on. Built once per parse, asked once per frame.
public sealed class AnnotationTimeline
{
    public static readonly AnnotationTimeline Empty = new(new List<Annotation>(), new List<AnnotationError>(), new List<Section>(), false, 0);

    readonly List<Annotation> annotations;
    readonly List<Section> sections;

    /// Sorted by Start; ties keep the file's order.
    public IReadOnlyList<Annotation> Annotations => annotations;
    public IReadOnlyList<AnnotationError> Errors { get; }
    /// In frame order.
    public IReadOnlyList<Section> Sections => sections;
    /// Whether the TAS has any # @line: only then is anything drawn.
    public bool HasAnnotationLines { get; }
    public int TotalFrames { get; }

    AnnotationTimeline(List<Annotation> annotations, List<AnnotationError> errors, List<Section> sections, bool hasLines, int totalFrames)
    {
        this.annotations = annotations;
        this.sections = sections;
        Errors = errors;
        HasAnnotationLines = hasLines;
        TotalFrames = totalFrames;
    }

    /// Whether a `# @Check` on a `# range:` line had no Frame Checker results to place it by (it
    /// shows at the bottom).
    public bool RangeWithoutResults { get; private init; }

    /// In frame order, at most one per frame.
    public IReadOnlyList<Pause> Pauses { get; private init; } = Array.Empty<Pause>();

    /// The pause before a frame, if there is one.
    public Pause? PauseAt(int frame)
    {
        for (int i = 0; i < Pauses.Count; i++)
            if (Pauses[i].Frame == frame) return Pauses[i];
        return null;
    }

    /// Longer pauses are surely a typo.
    public const float MaxPause = 60f;

    /// Reads the annotations among a TAS's comments. results gives the Frame Checker results
    /// that fit a file (StratResults), or null, to place `# @Check`s by.
    public static AnnotationTimeline Build(TasParse parse, Func<string, FrameCheckerRun> results = null)
    {
        var (comments, totalFrames, lineLength, fileLines) = parse;
        var read = new List<Annotation>();
        var errors = new List<AnnotationError>();
        var sections = new List<Section>();
        var pauses = new List<Pause>();
        bool hasLines = false;
        // other comments, for until=: CelesteTAS's Read also finds a label as any comment with its text
        var marks = new List<TasComment>();
        var lineErrors = new List<string>();
        // Frame Checker directives by the line they apply to, in file order
        var checks = new Dictionary<(string File, int Line), (TasComment First, string Target, List<(string, string)> Directives)>();
        var checkOrder = new List<(string File, int Line)>();
        // the groups a # @Check marks to be shown, with its own words if it has them
        var shown = new Dictionary<(string File, int Line), (TasComment Check, AnnotationLine Line, LabelSide Side)>();
        foreach (var c in comments)
        {
            var line = AnnotationLine.Parse(c.Text);
            if (line == null)
            {
                marks.Add(c);
                if (FrameCheckerLines.Parse(c.Text) is { } directive
                    && fileLines(c.File) is { } lines && FrameCheckerLines.Target(lines, c.Line) is { } target)
                {
                    var key = (c.File, target.Line);
                    if (!checks.TryGetValue(key, out var group)) { checks[key] = group = (c, target.Text, new()); checkOrder.Add(key); }
                    group.Directives.Add(directive);
                }
                continue;
            }
            hasLines = true;
            if (line.Error == null && line.Kind.Equals("Check", StringComparison.OrdinalIgnoreCase))
            {
                // the Frame Checker group above the same line as this, with the check's words
                lineErrors.Clear();
                var side = line.Options.TryGetValue("side", out string sideText) ? LabelSides.Parse(sideText, lineErrors) : LabelSide.Above;
                if (line.Shown().Trim().Length == 0)
                    errors.Add(new AnnotationError(c.File, c.Line, "Check needs the text to show"));
                else if (line.Options.Keys.FirstOrDefault(k => !k.Equals("side", StringComparison.OrdinalIgnoreCase)
                        && !AnnotationKinds.Timing.Contains(k, StringComparer.OrdinalIgnoreCase)) is string other)
                    errors.Add(new AnnotationError(c.File, c.Line, $"Check has no option \"{other}\" (there's side, for, until and lead)"));
                else if (side == null) errors.Add(new AnnotationError(c.File, c.Line, lineErrors[0]));
                else if (fileLines(c.File) is { } lines && FrameCheckerLines.Target(lines, c.Line) is { } target)
                    shown[(c.File, target.Line)] = (c, line, side.Value);
                continue;
            }
            if (line.Error == null && line.Kind.Equals("Pause", StringComparison.OrdinalIgnoreCase))
            {
                float seconds = 0;
                string pauseError = line.Options.Count > 0 ? "Pause takes seconds and maybe text, no options"
                    : line.Args.Count == 0 || !float.TryParse(line.Args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds <= 0 || seconds > MaxPause
                        ? $"Pause needs seconds above 0 and at most {MaxPause}, like 2 or 0.5"
                    : c.Frame >= totalFrames ? "no input line below it to pause before"
                    : pauses.Any(p => p.Frame == c.Frame) ? "a second pause before the same frame"
                    : null;
                if (pauseError != null) errors.Add(new AnnotationError(c.File, c.Line, pauseError));
                else pauses.Add(new Pause(c.Frame, seconds, line.Shown(1).Trim(), c.File, c.Line));
                continue;
            }
            if (line.Error == null && line.Kind.Equals("Speed", StringComparison.OrdinalIgnoreCase))
            {
                // played by the journal's playback file, which turns it into a breakpoint
                if (PlaybackFile.SpeedError(line, out _) is string speedError) errors.Add(new AnnotationError(c.File, c.Line, speedError));
                continue;
            }
            if (line.Error == null && line.Kind.Equals("Section", StringComparison.OrdinalIgnoreCase))
            {
                string name = string.Join(line.Separator, line.Args).Trim();
                if (name.Length == 0) errors.Add(new AnnotationError(c.File, c.Line, "Section needs a name"));
                else sections.Add(new Section(c.Frame, name));
                continue;
            }
            lineErrors.Clear();
            var a = AnnotationKinds.Read(line, c.File, c.Line, c.Frame, lineErrors);
            foreach (string e in lineErrors) errors.Add(new AnnotationError(c.File, c.Line, e));
            if (a != null) read.Add(a);
        }

        var kept = new List<Annotation>();
        foreach (var a in read)
        {
            string error = Resolve(a, marks, sections, totalFrames, lineLength);
            if (error == null) kept.Add(a);
            else errors.Add(new AnnotationError(a.File, a.Line, error));
        }
        // only the Frame Checker groups a # @Check marks are shown
        bool rangeWithoutResults = false;
        foreach (var key in checkOrder)
        {
            if (!shown.Remove(key, out var check)) continue;
            var (first, target, directives) = checks[key];
            if (first.Frame >= totalFrames) continue;
            int frames = Math.Max(FrameCheckerLines.Frames(target), FrameCheckerKind.MinFrames);
            // a range's check goes beside where its values end (Frame Checker's boxes), from the
            // results; any other, or one without results, at the bottom
            FrameWindow window = null;
            if (directives.Any(d => d.Item1 == "range"))
            {
                if (results?.Invoke(key.File) is not { } run) rangeWithoutResults = true;
                else if ((window = Window(run, fileLines(key.File), key.Line, out string problem)) == null)
                    errors.Add(new AnnotationError(check.Check.File, check.Check.Line, problem));
            }
            // the line's frames (at least MinFrames) from the line, unless the check's for=, until= or
            // lead= say otherwise, worked out like any annotation's
            var a = new Annotation
            {
                Kind = FrameCheckerKind.Instance, File = first.File, Line = first.Line, Anchor = first.Frame,
                Duration = Duration.For(frames), Place = AnnotationPlace.Bottom, Side = check.Side, Window = window,
                CheckedFrames = FrameCheckerLines.Frames(target),
                Text = check.Line.Shown(),
            };
            lineErrors.Clear();
            AnnotationKinds.ReadTiming(check.Line, a, lineErrors);
            string timingError = lineErrors.FirstOrDefault() ?? Resolve(a, marks, sections, totalFrames, lineLength);
            if (timingError == null) kept.Add(a);
            else errors.Add(new AnnotationError(check.Check.File, check.Check.Line, timingError));
        }
        foreach (var (check, _, _) in shown.Values)
            errors.Add(new AnnotationError(check.File, check.Line, "no Frame Checker line (# range, until, fail) for the same input line"));
        return new AnnotationTimeline(kept.OrderBy(a => a.Start).ToList(), errors, sections.OrderBy(s => s.Frame).ToList(), hasLines, totalFrames)
            { RangeWithoutResults = rangeWithoutResults, Pauses = pauses.OrderBy(p => p.Frame).ToList() };
    }

    // the window of the range on input line `line`, with the strat's own values from its lines
    static FrameWindow Window(FrameCheckerRun run, IReadOnlyList<string> lines, int line, out string problem)
    {
        var ranges = FrameCheckerRun.RangesIn(lines);
        problem = null;
        var targets = ranges.Select(r => FrameCheckerLines.Target(lines, r.Line)).ToList();
        int index = targets.FindIndex(t => t?.Line == line);
        if (index < 0) { problem = "window needs a # range: line for the same input line"; return null; }
        return FrameWindow.Of(run, index, targets.Select(t => t is { } x ? FrameCheckerLines.Frames(x.Text) : 0).ToList());
    }

    /// The name of the section a frame is in, or null before the first.
    public string SectionAt(int frame)
    {
        string name = null;
        foreach (var s in sections)
        {
            if (s.Frame > frame) break;
            name = s.Name;
        }
        return name;
    }

    static string Resolve(Annotation a, List<TasComment> marks, List<Section> sections, int totalFrames, Func<int, int> lineLength)
    {
        if (a.Anchor >= totalFrames) return "no input line below it to show on";
        a.Start = Math.Max(0, a.Anchor - a.Lead);
        switch (a.Duration.Kind)
        {
            case DurationKind.Frames:
                a.End = a.Anchor + a.Duration.Frames;
                break;
            case DurationKind.Line:
                a.End = a.Anchor + Math.Max(0, lineLength(a.Anchor));
                break;
            case DurationKind.Until:
                // the first section, label or other comment with that name below it
                string label = a.Duration.Label;
                int end = int.MaxValue;
                foreach (var s in sections) if (s.Frame > a.Anchor && s.Name == label) { end = Math.Min(end, s.Frame); break; }
                foreach (var m in marks) if (m.Frame > a.Anchor && m.Text == label) { end = Math.Min(end, m.Frame); break; }
                if (end == int.MaxValue) return $"no section or label \"{label}\" below it";
                a.End = end;
                break;
            default:
                a.End = totalFrames;
                break;
        }
        return a.End > a.Start ? null : "it shows on no frames";
    }

    /// Fills `into` with the annotations showing on a frame, in start order. Allocates nothing.
    public void ActiveAt(int frame, List<Annotation> into)
    {
        into.Clear();
        foreach (var a in annotations)
        {
            if (a.Start > frame) break;
            if (frame < a.End) into.Add(a);
        }
    }
}
