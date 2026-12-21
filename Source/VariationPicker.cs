using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// While watching a strat with Frame Checker durations, its trials are picked with the mouse on
/// Frame Checker's boxes: where each value of a range ends its line, from the trials with the values
/// playing on the ranges before it. Hovering a box outlines it with "frame n of m"; clicking it
/// watches that value (StratJournalManager.Pick). The values playing are lightly filled (an
/// outline would sit on Frame Checker's own).
public static class VariationPicker
{
    static readonly Color Mint = Calc.HexToColor("8be9c8");
    const float HitboxHalfWidth = 4, HitboxHeight = 11, LabelScale = 0.5f, LabelGap = 6;

    readonly record struct Target(int Range, int Value, float X, float Y, bool Playing, string Label);

    static readonly List<Target> targets = new();
    static string[] builtFor;
    static int hovered = -1;

    /// Once a game update while watching, before the bar takes the mouse: true when a click here
    /// picked a value.
    public static bool Update()
    {
        hovered = -1;
        if (!Active() || Engine.Scene is not Level level) return false;
        var at = RealInput.MousePosition;
        if (PlaybackControls.OverBar(at) || PlaybackControls.Toggle.Contains((int)at.X, (int)at.Y)) return false;
        // the box under the mouse; where several overlap, the one whose middle is nearest
        float nearest = float.MaxValue;
        for (int i = 0; i < targets.Count; i++)
        {
            var (topLeft, bottomRight) = Box(level, targets[i]);
            if (at.X < topLeft.X || at.X > bottomRight.X || at.Y < topLeft.Y || at.Y > bottomRight.Y) continue;
            float distance = Vector2.DistanceSquared(at, (topLeft + bottomRight) / 2);
            if (distance < nearest) (nearest, hovered) = (distance, i);
        }
        if (hovered < 0 || !RealInput.LeftPressed) return false;
        var target = targets[hovered];
        if (target.Playing || !StratJournalManager.Pick(target.Range, target.Value)) return false;
        Audio.Play(SFX.ui_main_button_select);
        return true;
    }

    // watching a strat with variations, not seeking or dragging; the targets worked out again when
    // the lines playing change
    static bool Active()
    {
        if (StratJournalManager.Watching == null || PlaybackControls.SeekingTo != null || PlaybackControls.Dragging
            || !StratJournalManager.CanSeek || StratJournalManager.Variations is not { } run) return false;
        if (!ReferenceEquals(builtFor, StratJournalManager.PlayingLines)) Build(run);
        return targets.Count > 0;
    }

    static void Build(FrameCheckerRun run)
    {
        builtFor = StratJournalManager.PlayingLines;
        targets.Clear();
        var playing = StratJournalManager.PlayingValues();
        var ranges = run.Ranges();
        for (int range = 0; range < ranges.Count && range < playing.Count; range++)
        {
            int length = ranges[range].End - ranges[range].Start + 1;
            foreach (var (value, x, y) in run.Ends(playing, range))
                targets.Add(new Target(range, value, x, y, value == playing[range], $"frame {value - ranges[range].Start + 1} of {length}"));
        }
    }

    // a target's box on the HUD, where Frame Checker draws it: Madeline's hitbox at the rounded end
    static (Vector2 TopLeft, Vector2 BottomRight) Box(Level level, Target target)
    {
        float x = MathF.Round(target.X), y = MathF.Round(target.Y);
        var a = AnnotationLayers.WorldToHud(level, new Vector2(x - HitboxHalfWidth, y - HitboxHeight));
        var b = AnnotationLayers.WorldToHud(level, new Vector2(x + HitboxHalfWidth, y));
        return (Vector2.Min(a, b), Vector2.Max(a, b));
    }

    /// Draws the hovered box and the playing ones, over the level.
    public sealed class Layer : Entity
    {
        public Layer()
        {
            Tag = Tags.HUD | Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
        }

        public override void Render()
        {
            if (Scene is not Level level || StratJournalManager.Watching == null || !Active()) return;
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (i != hovered && !target.Playing) continue;
                var (topLeft, bottomRight) = Box(level, target);
                var size = bottomRight - topLeft;
                if (target.Playing) Draw.Rect(topLeft + Vector2.One, size.X - 2, size.Y - 2, Mint * 0.25f);
                if (i != hovered) continue;
                Draw.HollowRect(topLeft - Vector2.One * 2, size.X + 4, size.Y + 4, Color.Black);
                Draw.HollowRect(topLeft - Vector2.One, size.X + 2, size.Y + 2, Mint);
                Draw.HollowRect(topLeft, size.X, size.Y, Mint);
                ActiveFont.DrawOutline(target.Label, new Vector2((topLeft.X + bottomRight.X) / 2, topLeft.Y - LabelGap),
                    new Vector2(0.5f, 1f), Vector2.One * LabelScale, Mint, 2f, Color.Black);
            }
        }
    }
}
