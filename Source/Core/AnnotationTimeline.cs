using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Celeste.Mod.StratJournal;

public readonly record struct TasComment(int Frame, string File, int Line, string Text);

public sealed record TasParse(IReadOnlyList<TasComment> Comments, int Frames, Func<int, int> LineLength,
    Func<string, IReadOnlyList<string>> FileLines);

public readonly record struct Section(int Frame, string Name);

public readonly record struct Pause(int Frame, float Seconds, string Text);

public readonly record struct AnnotationError(string File, int Line, string Message)
{
    string Place => $"{Path.GetFileName(File)}{(Line > 0 ? $" line {Line}" : "")}:";

    public override string ToString() => $"{Place} {Message}";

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

public sealed class AnnotationTimeline
{
    public static readonly AnnotationTimeline Empty = new(new List<Annotation>(), new List<AnnotationError>(), new List<Section>(), false, 0);

    readonly List<Annotation> annotations;
    readonly List<Section> sections;

    public IReadOnlyList<Annotation> Annotations => annotations;
    public IReadOnlyList<AnnotationError> Errors { get; }
    public IReadOnlyList<Section> Sections => sections;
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

    public bool RangeWithoutResults { get; private init; }

    public IReadOnlyList<Pause> Pauses { get; private init; } = Array.Empty<Pause>();

    public Pause? PauseAt(int frame)
    {
        for (int i = 0; i < Pauses.Count; i++)
            if (Pauses[i].Frame == frame) return Pauses[i];
        return null;
    }

    public static AnnotationTimeline Build(TasParse parse, Func<string, FrameCheckerRun> results = null) => new Reader(parse, results).Read();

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

    public void ActiveAt(int frame, List<Annotation> into)
    {
        into.Clear();
        foreach (var a in annotations)
        {
            if (a.Start > frame) break;
            if (frame < a.End) into.Add(a);
        }
    }

    sealed class CheckedLine
    {
        public string File, Text;
        public int Line;
        public TasComment? FirstDirective;
        public bool HasRange;
        public (TasComment Comment, CheckReading Reading)? Check;
    }

    sealed class Reader(TasParse parse, Func<string, FrameCheckerRun> results)
    {
        readonly List<Annotation> drawn = new(), kept = new();
        readonly List<AnnotationError> errors = new();
        readonly List<Section> sections = new();
        readonly List<Pause> pauses = new();
        readonly List<TasComment> plainComments = new();
        readonly List<CheckedLine> checkedLines = new();
        readonly HashSet<(string File, StratField Field)> said = new();
        bool hasLines, rangeWithoutResults;

        public AnnotationTimeline Read()
        {
            foreach (var comment in parse.Comments) Read(comment);
            foreach (var a in drawn) Keep(a, a.File, a.Line);
            foreach (var line in checkedLines.Where(l => l.Check != null && l.FirstDirective != null)) AddCheck(line);
            foreach (var line in checkedLines.Where(l => l.Check != null && l.FirstDirective == null)) Wrong(line.Check.Value.Comment, Mistakes.NoFrameCheckerLine());
            return new AnnotationTimeline(kept.OrderBy(a => a.Start).ToList(), errors, sections.OrderBy(s => s.Frame).ToList(), hasLines, parse.Frames)
                { RangeWithoutResults = rangeWithoutResults, Pauses = pauses.OrderBy(p => p.Frame).ToList() };
        }

        void Wrong(TasComment at, string message) => errors.Add(new AnnotationError(at.File, at.Line, message));

        void Read(TasComment c)
        {
            var reading = AnnotationKinds.Read(c.Text);
            hasLines |= reading != null;
            switch (reading)
            {
                case null:
                    plainComments.Add(c);
                    ReadDirective(c);
                    break;
                case WrongReading wrong:
                    foreach (string message in wrong.Errors) Wrong(c, message);
                    break;
                case DrawnReading { Annotation: var a }:
                    (a.File, a.Line, a.Anchor) = (c.File, c.Line, c.Frame);
                    drawn.Add(a);
                    break;
                case CheckReading check:
                    if (LineBelow(c) is { } below) below.Check = (c, check);
                    break;
                case SectionReading section:
                    sections.Add(new Section(c.Frame, section.Name));
                    break;
                case PauseReading pause:
                    if (c.Frame >= parse.Frames) Wrong(c, Mistakes.NoInputBelow());
                    else if (pauses.Any(p => p.Frame == c.Frame)) Wrong(c, Mistakes.Twice("Pause"));
                    else pauses.Add(new Pause(c.Frame, pause.Seconds, pause.Text));
                    break;
                case StratReading { Once: true } strat:
                    if (!said.Add((c.File, strat.Field))) Wrong(c, Mistakes.Twice(strat.Field.ToString()));
                    break;
            }
        }

        void ReadDirective(TasComment c)
        {
            if (FrameCheckerLines.Parse(c.Text) is not { } directive || LineBelow(c) is not { } line) return;
            line.FirstDirective ??= c;
            line.HasRange |= directive.Name == "range";
        }

        CheckedLine LineBelow(TasComment c)
        {
            if (parse.FileLines(c.File) is not { } lines || FrameCheckerLines.Target(lines, c.Line) is not { } target) return null;
            var line = checkedLines.Find(l => l.File == c.File && l.Line == target.Line);
            if (line == null) checkedLines.Add(line = new CheckedLine { File = c.File, Line = target.Line, Text = target.Text });
            return line;
        }

        void AddCheck(CheckedLine line)
        {
            var (first, (comment, check)) = (line.FirstDirective.Value, line.Check.Value);
            if (first.Frame >= parse.Frames) return;
            int frames = FrameCheckerLines.Frames(line.Text);
            Keep(new Annotation
            {
                Kind = check.Kind, File = first.File, Line = first.Line, Anchor = first.Frame, CheckedFrames = frames,
                Duration = check.Duration ?? Duration.For(Math.Max(frames, CheckKind.MinReadableFrames)), Lead = check.Lead,
                Text = check.Text, Place = AnnotationPlace.Bottom, Side = check.Side, Ends = line.HasRange ? Ends(line, comment) : null,
            }, comment.File, comment.Line);
        }

        List<(int Value, float X, float Y)> Ends(CheckedLine line, TasComment check)
        {
            if (results?.Invoke(line.File) is not { } run) { rangeWithoutResults = true; return null; }
            var lines = parse.FileLines(line.File);
            var ranged = FrameCheckerRun.RangesIn(lines).Select(r => FrameCheckerLines.Target(lines, r.Line)).ToList();
            int index = ranged.FindIndex(t => t?.Line == line.Line);
            if (index < 0) { Wrong(check, Mistakes.NoFrameCheckerLine()); return null; }
            return run.Ends(ranged.Select(t => t is { } x ? FrameCheckerLines.Frames(x.Text) : 0).ToList(), index);
        }

        void Keep(Annotation a, string file, int line)
        {
            if (Mistake(a) is string mistake) errors.Add(new AnnotationError(file, line, mistake));
            else kept.Add(a);
        }

        string Mistake(Annotation a)
        {
            if (a.Anchor >= parse.Frames) return Mistakes.NoInputBelow();
            a.Start = Math.Max(0, a.Anchor - a.Lead);
            switch (a.Duration.Kind)
            {
                case DurationKind.Frames: a.End = a.Anchor + a.Duration.Frames; break;
                case DurationKind.Line: a.End = a.Anchor + parse.LineLength(a.Anchor); break;
                case DurationKind.End: a.End = parse.Frames; break;
                case DurationKind.Until:
                    if (FirstNamed(a.Duration.Label, a.Anchor) is not int end) return Mistakes.NoLabelBelow(a.Duration.Label);
                    a.End = end;
                    break;
            }
            return null;
        }

        // CelesteTAS's Read takes any comment as a label too
        int? FirstNamed(string label, int after) =>
            sections.Where(s => s.Frame > after && s.Name == label).Select(s => (int?)s.Frame)
                .Concat(plainComments.Where(c => c.Frame > after && c.Text == label).Select(c => (int?)c.Frame)).Min();
    }
}
