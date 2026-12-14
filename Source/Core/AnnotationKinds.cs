using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// A kind of annotation: its arguments, options and default duration. A new kind is a class here,
/// registered in AnnotationKinds, plus a renderer in the game.
public abstract class AnnotationKind
{
    public abstract string Name { get; }
    public abstract Duration DefaultDuration { get; }
    /// Options besides for, until and lead.
    public virtual IReadOnlyList<string> Options => Array.Empty<string>();
    /// Fills the annotation's fields from the line.
    public abstract void Read(AnnotationLine line, Annotation a, List<string> errors);

    protected static bool Number(string text, string what, List<string> errors, out float value)
    {
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        errors.Add($"{what} \"{text}\" isn't a number");
        return false;
    }

    /// A label given after the numbers, or as label=.
    protected static string Label(AnnotationLine line, int after, List<string> errors)
    {
        string positional = line.Args.Count > after ? string.Join(line.Separator, line.Args.Skip(after)) : null;
        bool named = line.Options.TryGetValue("label", out string option);
        if (positional != null && named) errors.Add("give the label once, after the numbers or as label=");
        return positional ?? option ?? "";
    }
}

/// `#@ Text, words, at=top|bottom|center|player`: a caption.
public sealed class TextKind : AnnotationKind
{
    static readonly string[] Extra = { "at" };
    public override string Name => "Text";
    public override Duration DefaultDuration => Duration.For(60);
    public override IReadOnlyList<string> Options => Extra;

    public override void Read(AnnotationLine line, Annotation a, List<string> errors)
    {
        a.Text = string.Join(line.Separator, line.Args);
        if (a.Text.Trim().Length == 0) errors.Add("Text needs the text to show");
        a.Place = AnnotationPlace.Top;
        if (!line.Options.TryGetValue("at", out string at)) return;
        switch (at.ToLowerInvariant())
        {
            case "top": a.Place = AnnotationPlace.Top; break;
            case "bottom": a.Place = AnnotationPlace.Bottom; break;
            case "center" or "centre": a.Place = AnnotationPlace.Center; break;
            case "player": a.Place = AnnotationPlace.Player; break;
            default: errors.Add($"at=\"{at}\" isn't top, bottom, center or player"); break;
        }
    }
}

/// `#@ Marker, x, y[, label]`: an arrow pointing at a spot in the room.
public sealed class MarkerKind : AnnotationKind
{
    static readonly string[] Extra = { "label" };
    public override string Name => "Marker";
    public override Duration DefaultDuration => Duration.ToEnd;
    public override IReadOnlyList<string> Options => Extra;

    public override void Read(AnnotationLine line, Annotation a, List<string> errors)
    {
        if (line.Args.Count < 2) { errors.Add("Marker needs x and y (world pixels)"); return; }
        Number(line.Args[0], "x", errors, out float x);
        Number(line.Args[1], "y", errors, out float y);
        (a.X, a.Y) = (x, y);
        a.Text = Label(line, 2, errors);
    }
}

/// `#@ Zone, x, y, width, height[, label]`: a rectangle in the room.
public sealed class ZoneKind : AnnotationKind
{
    static readonly string[] Extra = { "label" };
    public override string Name => "Zone";
    public override Duration DefaultDuration => Duration.ToEnd;
    public override IReadOnlyList<string> Options => Extra;

    public override void Read(AnnotationLine line, Annotation a, List<string> errors)
    {
        if (line.Args.Count < 4) { errors.Add("Zone needs x, y, width and height (world pixels)"); return; }
        bool numbers = Number(line.Args[0], "x", errors, out float x) & Number(line.Args[1], "y", errors, out float y)
            & Number(line.Args[2], "width", errors, out float w) & Number(line.Args[3], "height", errors, out float h);
        (a.X, a.Y, a.Width, a.Height) = (x, y, w, h);
        if (numbers && (w <= 0 || h <= 0)) errors.Add("Zone's width and height must be above 0");
        a.Text = Label(line, 4, errors);
    }
}

public static class AnnotationKinds
{
    static readonly Dictionary<string, AnnotationKind> Kinds = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] Timing = { "for", "until", "lead" };

    /// Lines about the strat itself, read by the journal: `#@ Strat, name`, `#@ Tags, …`, `#@ Note, …`,
    /// `#@ Category, …`, `#@ Checkpoint, …`, `#@ Credit, …`.
    public static readonly IReadOnlySet<string> Header = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Strat", "Tags", "Note", "Category", "Checkpoint", "Credit", "Date", "Room" };

    /// Kinds planned for later phases: accepted now, so files that use them have no errors yet.
    public static readonly IReadOnlySet<string> Planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Prompt", "Setup", "Train", "TrainEnd", "Goal", "Fail", "Timing", "MaxFrames", "Sound", "Trail" };

    static AnnotationKinds()
    {
        foreach (var kind in new AnnotationKind[] { new TextKind(), new MarkerKind(), new ZoneKind() })
            Kinds[kind.Name] = kind;
    }

    public static AnnotationKind Get(string name) => Kinds.GetValueOrDefault(name);
    public static IEnumerable<string> Names => Kinds.Keys;

    /// The annotation a line describes, with its duration as written (AnnotationTimeline works out the
    /// frames). Null with errors when it's wrong; null without errors for header and planned kinds.
    public static Annotation Read(AnnotationLine line, string file, int lineNumber, int anchor, List<string> errors)
    {
        if (line.Error != null) { errors.Add(line.Error); return null; }
        if (Header.Contains(line.Kind) || Planned.Contains(line.Kind)) return null;
        var kind = Get(line.Kind);
        if (kind == null) { errors.Add($"no annotation kind \"{line.Kind}\" (there's {string.Join(", ", Names)})"); return null; }

        int before = errors.Count;
        var a = new Annotation { Kind = kind, File = file, Line = lineNumber, Anchor = anchor, Duration = kind.DefaultDuration };
        foreach (string name in line.Options.Keys)
            if (!Timing.Contains(name, StringComparer.OrdinalIgnoreCase) && !kind.Options.Contains(name, StringComparer.OrdinalIgnoreCase))
                errors.Add($"{kind.Name} has no option \"{name}\" (put text that contains = in quotes)");
        ReadTiming(line, a, errors);
        kind.Read(line, a, errors);
        return errors.Count == before ? a : null;
    }

    static void ReadTiming(AnnotationLine line, Annotation a, List<string> errors)
    {
        bool hasFor = line.Options.TryGetValue("for", out string f), hasUntil = line.Options.TryGetValue("until", out string u);
        if (hasFor && hasUntil) errors.Add("give for or until, not both");
        if (hasFor)
        {
            if (f.Equals("line", StringComparison.OrdinalIgnoreCase)) a.Duration = Duration.OfLine;
            else if (int.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0) a.Duration = Duration.For(n);
            else errors.Add($"for=\"{f}\" isn't a number of frames above 0, or line");
        }
        if (hasUntil)
        {
            if (u.Equals("end", StringComparison.OrdinalIgnoreCase)) a.Duration = Duration.ToEnd;
            else if (u.Length > 0) a.Duration = Duration.Until(u);
            else errors.Add("until needs a label, or end");
        }
        if (line.Options.TryGetValue("lead", out string lead))
        {
            if (int.TryParse(lead, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) a.Lead = n;
            else errors.Add($"lead=\"{lead}\" isn't a number of frames");
        }
    }
}
