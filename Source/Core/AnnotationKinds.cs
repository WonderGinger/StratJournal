using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// What a `# @` line says, as its kind reads it. What depends on the lines around it (its frames, the
/// input line below it) is AnnotationTimeline's to work out.
public abstract record AnnotationReading;

/// A line with mistakes: it says nothing else.
public sealed record WrongReading(IReadOnlyList<string> Errors) : AnnotationReading;
/// Something to draw, without its place in the TAS yet.
public sealed record DrawnReading(Annotation Annotation) : AnnotationReading;
/// Words for the Frame Checker lines above the same input line; no duration of its own is null.
public sealed record CheckReading(CheckKind Kind, string Text, LabelSide Side, Duration? Duration, int Lead) : AnnotationReading;
public sealed record SectionReading(string Name) : AnnotationReading;
public sealed record PauseReading(float Seconds, string Text) : AnnotationReading;
public sealed record SpeedReading(float Speed) : AnnotationReading;
/// Something about the strat itself: the line's text, and its arguments. Once when a strat has one.
public sealed record StratReading(StratField Field, string Value, IReadOnlyList<string> Values, bool Once) : AnnotationReading;

public enum StratField { Strat, Checkpoint, Category, Room, Tags, Credit, Date, Note }

/// A kind of `# @` line: its name, its options, and how it's read. A new kind is a class here,
/// listed in AnnotationKinds; one that's drawn also needs a renderer in the game.
public abstract class AnnotationKind
{
    public abstract string Name { get; }
    public virtual IReadOnlyList<string> Options => Array.Empty<string>();
    /// Reads a line of this kind. What it returns counts only when it adds no errors.
    public abstract AnnotationReading Read(AnnotationLine line, List<string> errors);

    protected static bool Number(string text, string what, List<string> errors, out float value)
    {
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        errors.Add(Mistakes.WrongValue(what, text, "number"));
        return false;
    }

    /// side=, above when it isn't given.
    protected static LabelSide Side(AnnotationLine line, List<string> errors) =>
        line.Options.TryGetValue("side", out string side) ? LabelSides.Parse(side, errors) ?? LabelSide.Above : LabelSide.Above;

    /// for=, until= and lead=: how long it shows (null when the line doesn't say), and how much earlier.
    protected static (Duration? Duration, int Lead) Timing(AnnotationLine line, List<string> errors)
    {
        Duration? duration = null;
        int lead = 0;
        bool hasFor = line.Options.TryGetValue("for", out string f), hasUntil = line.Options.TryGetValue("until", out string u);
        if (hasFor && hasUntil) errors.Add(Mistakes.ForAndUntil());
        if (hasFor)
        {
            if (f.Equals("line", StringComparison.OrdinalIgnoreCase)) duration = Duration.OfLine;
            else if (int.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0) duration = Duration.For(n);
            else errors.Add(Mistakes.WrongValue("for", f, "> 0, line"));
        }
        if (hasUntil)
        {
            if (u.Equals("end", StringComparison.OrdinalIgnoreCase)) duration = Duration.ToEnd;
            else if (u.Length > 0) duration = Duration.Until(u);
            else errors.Add(Mistakes.Empty("until"));
        }
        if (line.Options.TryGetValue("lead", out string text) && !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out lead))
            errors.Add(Mistakes.WrongValue("lead", text, ">= 0"));
        return (duration, lead);
    }

    /// A label given after the numbers, or as label=.
    protected static string Label(AnnotationLine line, int after, List<string> errors)
    {
        string positional = line.Args.Count > after ? line.Shown(after) : null;
        bool named = line.Options.TryGetValue("label", out string option);
        if (positional != null && named) errors.Add(Mistakes.Twice("label"));
        return positional ?? AnnotationLine.Shown(option ?? "");
    }
}

/// A kind that's drawn on some frames.
public abstract class DrawnKind : AnnotationKind
{
    protected abstract Duration DefaultDuration { get; }
    /// Fills the annotation's fields from the line.
    protected abstract void Fill(Annotation a, AnnotationLine line, List<string> errors);

    public sealed override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        var (duration, lead) = Timing(line, errors);
        var a = new Annotation { Kind = this, Duration = duration ?? DefaultDuration, Lead = lead };
        Fill(a, line, errors);
        return new DrawnReading(a);
    }
}

/// `# @Text, words, at=top|bottom|center|player, side=above|below|left|right, x=, y=`: a caption,
/// moved by x and y (game pixels), and on that side of Madeline with at=player (above by default).
public sealed class TextKind : DrawnKind
{
    static readonly string[] All = { "at", "side", "x", "y", "for", "until", "lead" };
    public override string Name => "Text";
    protected override Duration DefaultDuration => Duration.For(60);
    public override IReadOnlyList<string> Options => All;

    protected override void Fill(Annotation a, AnnotationLine line, List<string> errors)
    {
        a.Text = line.Shown();
        if (a.Text.Trim().Length == 0) errors.Add(Mistakes.Empty(Name));
        if (line.Options.TryGetValue("x", out string x) && Number(x, "x", errors, out float dx)) a.X = dx;
        if (line.Options.TryGetValue("y", out string y) && Number(y, "y", errors, out float dy)) a.Y = dy;
        a.Place = AnnotationPlace.Top;
        a.Side = Side(line, errors);
        string at = line.Options.GetValueOrDefault("at", "top");
        if (line.Options.ContainsKey("side") && !at.Equals("player", StringComparison.OrdinalIgnoreCase)) errors.Add(Mistakes.WrongValue("side", line.Options["side"], "only with at=player"));
        switch (at.ToLowerInvariant())
        {
            case "top": a.Place = AnnotationPlace.Top; break;
            case "bottom": a.Place = AnnotationPlace.Bottom; break;
            case "center" or "centre": a.Place = AnnotationPlace.Center; break;
            case "player": a.Place = AnnotationPlace.Player; break;
            default: errors.Add(Mistakes.WrongValue("at", at, "top, bottom, center, player")); break;
        }
    }
}

/// `# @Marker, x, y[, label], side=above|below|left|right`: a pin on a spot in the room, its stem
/// and label on that side of it (above by default).
public sealed class MarkerKind : DrawnKind
{
    static readonly string[] All = { "label", "side", "for", "until", "lead" };
    public override string Name => "Marker";
    protected override Duration DefaultDuration => Duration.ToEnd;
    public override IReadOnlyList<string> Options => All;

    protected override void Fill(Annotation a, AnnotationLine line, List<string> errors)
    {
        if (line.Args.Count < 2) { errors.Add(Mistakes.Missing(Name, "x, y")); return; }
        Number(line.Args[0], "x", errors, out float x);
        Number(line.Args[1], "y", errors, out float y);
        (a.X, a.Y) = (x, y);
        a.Text = Label(line, 2, errors);
        a.Side = Side(line, errors);
    }
}

/// `# @Zone, left, top, right, bottom[, label], side=above|below|left|right`: a rectangle in the
/// room, its edges in world pixels as CelesteTAS copies a selected area (right-drag with the info
/// HUD key held), its label outside that edge (above by default). Right and bottom are inside it,
/// so it's right - left + 1 pixels wide.
public sealed class ZoneKind : DrawnKind
{
    static readonly string[] All = { "label", "side", "for", "until", "lead" };
    public override string Name => "Zone";
    protected override Duration DefaultDuration => Duration.ToEnd;
    public override IReadOnlyList<string> Options => All;

    protected override void Fill(Annotation a, AnnotationLine line, List<string> errors)
    {
        if (line.Args.Count < 4) { errors.Add(Mistakes.Missing(Name, "left, top, right, bottom")); return; }
        bool numbers = Number(line.Args[0], "left", errors, out float left) & Number(line.Args[1], "top", errors, out float top)
            & Number(line.Args[2], "right", errors, out float right) & Number(line.Args[3], "bottom", errors, out float bottom);
        (a.X, a.Y, a.Width, a.Height) = (left, top, right - left + 1, bottom - top + 1);
        if (numbers && right < left) errors.Add(Mistakes.WrongValue("right", line.Args[2], $">= {line.Args[0]}"));
        if (numbers && bottom < top) errors.Add(Mistakes.WrongValue("bottom", line.Args[3], $">= {line.Args[1]}"));
        a.Text = Label(line, 4, errors);
        a.Side = Side(line, errors);
    }
}

/// `# @Check, words, side=above|below|left|right`: marks the Frame Checker lines (FrameCheckerLines)
/// above the same input line to be shown, in its words: beside the range's boxes when there are
/// results, else at the bottom.
public sealed class CheckKind : AnnotationKind
{
    // shorter than this can't be read
    public const int MinFrames = 30;
    static readonly string[] All = { "side", "for", "until", "lead" };
    public override string Name => "Check";
    public override IReadOnlyList<string> Options => All;

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        string text = line.Shown();
        if (text.Trim().Length == 0) errors.Add(Mistakes.Empty(Name));
        var side = Side(line, errors);
        var (duration, lead) = Timing(line, errors);
        return new CheckReading(this, text, side, duration, lead);
    }
}

/// `# @Section, name`: titles the part of the strat from its frame to the next section.
public sealed class SectionKind : AnnotationKind
{
    public override string Name => "Section";

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        string name = line.Joined;
        if (name.Length == 0) errors.Add(Mistakes.Empty(Name));
        return new SectionReading(name);
    }
}

/// `# @Speed, n`: the lines below it play at that speed, until the next one.
public sealed class SpeedKind : AnnotationKind
{
    public override string Name => "Speed";

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        float speed = 1f;
        // CelesteTAS fast-forwards at FastSpeed, hiding annotations
        if (line.Args.Count == 0) errors.Add(Mistakes.Empty(Name));
        else if (line.Args.Count != 1 || !float.TryParse(line.Args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || !(speed > 0 && speed < PlaybackFile.FastSpeed))
            errors.Add(Mistakes.WrongValue(Name, line.Joined, $"> 0, < {PlaybackFile.FastSpeed}"));
        return new SpeedReading(speed);
    }
}

/// `# @Pause, seconds[, text]`: playback stops before the line below it for that long.
public sealed class PauseKind : AnnotationKind
{
    /// Longer pauses are surely a typo.
    const float MaxSeconds = 60f;
    public override string Name => "Pause";

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        float seconds = 0;
        if (line.Args.Count == 0) errors.Add(Mistakes.Empty(Name));
        else if (!float.TryParse(line.Args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || !(seconds > 0 && seconds <= MaxSeconds))
            errors.Add(Mistakes.WrongValue(Name, line.Args[0], $"> 0, <= {MaxSeconds}"));
        return new PauseReading(seconds, line.Shown(1).Trim());
    }
}

/// A line about the strat itself, for the journal: `# @Strat, name`, `# @Tags, a, b`, `# @Note, text`.
public class StratKind(StratField field, bool once = true, bool canBeEmpty = false) : AnnotationKind
{
    public override string Name { get; } = field.ToString();

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        var values = line.Args.Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        if (values.Count == 0 && !canBeEmpty) errors.Add(Mistakes.Empty(Name));
        return new StratReading(field, line.Joined, values, once);
    }
}

/// `# @Date, 2026-12-14`: a day, a month or a year.
public sealed class DateKind() : StratKind(StratField.Date)
{
    static readonly string[] Formats = { "yyyy-MM-dd", "yyyy-MM", "yyyy" };

    public override AnnotationReading Read(AnnotationLine line, List<string> errors)
    {
        string date = line.Joined;
        if (date.Length > 0 && !DateOnly.TryParseExact(date, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            errors.Add(Mistakes.WrongValue(Name, date, "2026-12-14, 2026-12, 2026"));
        return base.Read(line, errors);
    }
}

public static class AnnotationKinds
{
    /// Every kind, in the order mistakes list them.
    public static readonly IReadOnlyList<AnnotationKind> All = new AnnotationKind[]
    {
        new StratKind(StratField.Strat, canBeEmpty: true),
        new StratKind(StratField.Checkpoint),
        new StratKind(StratField.Category),
        new StratKind(StratField.Room),
        new StratKind(StratField.Tags, once: false),
        new StratKind(StratField.Credit, once: false),
        new DateKind(),
        new StratKind(StratField.Note, once: false),
        new TextKind(), new MarkerKind(), new ZoneKind(), new CheckKind(), new SectionKind(), new SpeedKind(), new PauseKind(),
    };

    static readonly Dictionary<string, AnnotationKind> ByName = All.ToDictionary(k => k.Name, StringComparer.OrdinalIgnoreCase);

    /// What a comment says, or null when it isn't a `# @` line.
    public static AnnotationReading Read(string comment)
    {
        if (AnnotationLine.Parse(comment) is not { } line) return null;
        if (line.Error != null) return new WrongReading(new[] { line.Error });
        if (!ByName.TryGetValue(line.Kind, out var kind))
            return new WrongReading(new[] { Mistakes.UnknownKind(line.Kind, string.Join(", ", All.Select(k => k.Name))) });

        var errors = new List<string>();
        foreach (string name in line.Options.Keys)
            if (!kind.Options.Contains(name, StringComparer.OrdinalIgnoreCase))
                errors.Add(Mistakes.UnknownOption(kind.Name, name, kind.Options.Count > 0 ? string.Join(", ", kind.Options) : "none"));
        var reading = kind.Read(line, errors);
        return errors.Count == 0 ? reading : new WrongReading(errors);
    }
}
