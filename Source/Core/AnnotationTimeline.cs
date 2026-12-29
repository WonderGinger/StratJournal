using System;
using System.Collections.Generic;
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
        // Frame Checker directives by the line they apply to, in file order
        var checks = new Dictionary<(string File, int Line), (TasComment First, string Target, List<(string, string)> Directives)>();
        var checkOrder = new List<(string File, int Line)>();
        // the groups a # @Check marks to be shown, with its own words if it has them
        var shown = new Dictionary<(string File, int Line), (TasComment Comment, CheckReading Reading)>();
        // the lines a strat has one of, by their file
        var once = new HashSet<(string File, StratField Field)>();
        foreach (var c in comments)
        {
            void Wrong(string message) => errors.Add(new AnnotationError(c.File, c.Line, message));
            var reading = AnnotationKinds.Read(c.Text);
            hasLines |= reading != null;
            switch (reading)
            {
                case null:
                    marks.Add(c);
                    if (FrameCheckerLines.Parse(c.Text) is { } directive
                        && fileLines(c.File) is { } lines && FrameCheckerLines.Target(lines, c.Line) is { } target)
                    {
                        var key = (c.File, target.Line);
                        if (!checks.TryGetValue(key, out var group)) { checks[key] = group = (c, target.Text, new()); checkOrder.Add(key); }
                        group.Directives.Add(directive);
                    }
                    break;
                case WrongReading wrong:
                    foreach (string message in wrong.Errors) Wrong(message);
                    break;
                case DrawnReading { Annotation: var a }:
                    (a.File, a.Line, a.Anchor) = (c.File, c.Line, c.Frame);
                    read.Add(a);
                    break;
                case CheckReading check:
                    // the Frame Checker group above the same line as this, with the check's words
                    if (fileLines(c.File) is { } around && FrameCheckerLines.Target(around, c.Line) is { } below)
                        shown[(c.File, below.Line)] = (c, check);
                    break;
                case SectionReading section:
                    sections.Add(new Section(c.Frame, section.Name));
                    break;
                case PauseReading pause:
                    if (c.Frame >= totalFrames) Wrong(Mistakes.NoInputBelow());
                    else if (pauses.Any(p => p.Frame == c.Frame)) Wrong(Mistakes.Twice("Pause"));
                    else pauses.Add(new Pause(c.Frame, pause.Seconds, pause.Text, c.File, c.Line));
                    break;
                case StratReading { Once: true } strat:
                    if (!once.Add((c.File, strat.Field))) Wrong(Mistakes.Twice(strat.Field.ToString()));
                    break;
                // a speed is played by the playback file, and the rest is the journal's
            }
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
            int frames = Math.Max(FrameCheckerLines.Frames(target), CheckKind.MinFrames);
            // a range's check goes beside where its values end (Frame Checker's boxes), from the
            // results; any other, or one without results, at the bottom
            List<(int Value, float X, float Y)> ends = null;
            if (directives.Any(d => d.Item1 == "range"))
            {
                if (results?.Invoke(key.File) is not { } run) rangeWithoutResults = true;
                else if ((ends = Ends(run, fileLines(key.File), key.Line, out string problem)) == null)
                    errors.Add(new AnnotationError(check.Comment.File, check.Comment.Line, problem));
            }
            // the line's frames (at least MinFrames), unless the check says otherwise
            var a = new Annotation
            {
                Kind = check.Reading.Kind, File = first.File, Line = first.Line, Anchor = first.Frame,
                Duration = check.Reading.Duration ?? Duration.For(frames), Lead = check.Reading.Lead,
                Place = AnnotationPlace.Bottom, Side = check.Reading.Side, Ends = ends,
                CheckedFrames = FrameCheckerLines.Frames(target), Text = check.Reading.Text,
            };
            string timingError = Resolve(a, marks, sections, totalFrames, lineLength);
            if (timingError == null) kept.Add(a);
            else errors.Add(new AnnotationError(check.Comment.File, check.Comment.Line, timingError));
        }
        foreach (var (comment, _) in shown.Values)
            errors.Add(new AnnotationError(comment.File, comment.Line, Mistakes.NoFrameCheckerLine()));
        return new AnnotationTimeline(kept.OrderBy(a => a.Start).ToList(), errors, sections.OrderBy(s => s.Frame).ToList(), hasLines, totalFrames)
            { RangeWithoutResults = rangeWithoutResults, Pauses = pauses.OrderBy(p => p.Frame).ToList() };
    }

    // where the values of the range on input line `line` end it, with the strat's own values before it
    static List<(int Value, float X, float Y)> Ends(FrameCheckerRun run, IReadOnlyList<string> lines, int line, out string problem)
    {
        var ranges = FrameCheckerRun.RangesIn(lines);
        problem = null;
        var targets = ranges.Select(r => FrameCheckerLines.Target(lines, r.Line)).ToList();
        int index = targets.FindIndex(t => t?.Line == line);
        if (index < 0) { problem = Mistakes.NoFrameCheckerLine(); return null; }
        return run.Ends(targets.Select(t => t is { } x ? FrameCheckerLines.Frames(x.Text) : 0).ToList(), index);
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
        if (a.Anchor >= totalFrames) return Mistakes.NoInputBelow();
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
                if (end == int.MaxValue) return Mistakes.NoLabelBelow(label);
                a.End = end;
                break;
            default:
                a.End = totalFrames;
                break;
        }
        return a.End > a.Start ? null : Mistakes.NeverShown();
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
