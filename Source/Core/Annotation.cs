using System.Collections.Generic;

namespace Celeste.Mod.StratJournal;

public enum AnnotationPlace { Top, Bottom, Center, Player }

public enum LabelSide { Above, Below, Left, Right }

public static class LabelSides
{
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

public readonly record struct Duration(DurationKind Kind, int Frames = 0, string Label = null)
{
    public static Duration For(int frames) => new(DurationKind.Frames, frames);
    public static readonly Duration OfLine = new(DurationKind.Line);
    public static readonly Duration ToEnd = new(DurationKind.End);
    public static Duration Until(string label) => new(DurationKind.Until, 0, label);
}

public sealed class Annotation
{
    public AnnotationKind Kind { get; init; }
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int Anchor { get; set; }
    public Duration Duration { get; set; }
    public int Lead { get; set; }
    public int Start { get; set; }
    public int End { get; set; }

    public string Text { get; set; } = "";
    public AnnotationPlace Place { get; set; }
    public LabelSide Side { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public List<(int Value, float X, float Y)> Ends { get; set; }
    public int CheckedFrames { get; init; }
}
