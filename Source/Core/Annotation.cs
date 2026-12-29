using System.Collections.Generic;

namespace Celeste.Mod.StratJournal;

/// Where a caption sits: at the top, bottom or middle of the screen, or above Madeline.
public enum AnnotationPlace { Top, Bottom, Center, Player }

/// Which side of what it labels a label is on: a marker's spot, a zone, a check's boxes, or Madeline
/// for a caption at her (`side=`).
public enum LabelSide { Above, Below, Left, Right }

public static class LabelSides
{
    /// A side= value, or null with the error in `errors`.
    public static LabelSide? Parse(string text, List<string> errors)
    {
        switch (text.ToLowerInvariant())
        {
            case "above": return LabelSide.Above;
            case "below": return LabelSide.Below;
            case "left": return LabelSide.Left;
            case "right": return LabelSide.Right;
            default: errors.Add(Mistakes.WrongValue("side", text, "above, below, left, right")); return null;
        }
    }
}

public enum DurationKind { Frames, Line, Until, End }

/// How long an annotation shows, as written: some frames, the input line below it, until a label,
/// or until the end.
public readonly record struct Duration(DurationKind Kind, int Frames = 0, string Label = null)
{
    public static Duration For(int frames) => new(DurationKind.Frames, frames);
    public static readonly Duration OfLine = new(DurationKind.Line);
    public static readonly Duration ToEnd = new(DurationKind.End);
    public static Duration Until(string label) => new(DurationKind.Until, 0, label);
}

/// One annotation, ready to draw: what it shows, and the frames it shows on (Start <= frame < End).
public sealed class Annotation
{
    public AnnotationKind Kind { get; init; }
    public string File { get; set; } = "";
    public int Line { get; set; }
    /// The frame of the input line below the comment.
    public int Anchor { get; set; }
    public Duration Duration { get; set; }
    /// Frames to show before the anchor.
    public int Lead { get; set; }
    public int Start { get; set; }
    public int End { get; set; }

    /// A caption, or a marker's or zone's label.
    public string Text { get; set; } = "";
    public AnnotationPlace Place { get; set; }
    public LabelSide Side { get; set; }
    /// World position, and a zone's size; for a caption, how far it's moved (game pixels).
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    /// Where each value of a `# @Check`'s range ends its line, from the strat's Frame Checker results; null without them.
    public List<(int Value, float X, float Y)> Ends { get; set; }
    /// A `# @Check`'s input line's frames from the anchor (0 for a command line).
    public int CheckedFrames { get; init; }
}
