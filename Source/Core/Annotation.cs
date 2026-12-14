namespace Celeste.Mod.StratJournal;

/// Where a caption sits: at the top, bottom or middle of the screen, or above Madeline.
public enum AnnotationPlace { Top, Bottom, Center, Player }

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
    public string File { get; init; } = "";
    public int Line { get; init; }
    /// The frame of the input line below the comment.
    public int Anchor { get; init; }
    public Duration Duration { get; set; }
    /// Frames to show before the anchor.
    public int Lead { get; set; }
    public int Start { get; set; }
    public int End { get; set; }

    /// A caption, or a marker's or zone's label.
    public string Text { get; set; } = "";
    public AnnotationPlace Place { get; set; }
    /// World position, and a zone's size.
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    /// A `#@ Check, window`'s values, from the strat's Frame Checker results.
    public FrameWindow Window { get; set; }
}
