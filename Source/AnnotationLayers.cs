using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// Draws the playing TAS's annotations for the frame on screen: zones and markers in the room's
/// pixels, captions and labels in the HUD (1920×1080). What shows depends only on the frame, so
/// savestates, stepping back and restarts need nothing special.
public static class AnnotationLayers
{
    static readonly Color Accent = Calc.HexToColor("ffd84a");
    public static readonly Color SectionColor = Calc.HexToColor("a0c4ff"), FrameCheckerColor = Calc.HexToColor("8be9c8");
    const float CaptionScale = 0.7f, LabelScale = 0.5f, Stroke = 2f;

    public static void AddTo(Level level)
    {
        level.Add(new WorldLayer());
        level.Add(new HudLayer());
        level.Add(new PlaybackGhost());
        level.Add(new PlaybackBar());
        level.Add(new VariationPicker.Layer());
    }

    /// The playing TAS's timeline, when it's a strat (it has # @lines) and annotations are on.
    static AnnotationTimeline Showing()
    {
        var timeline = StratJournalManager.Timeline;
        bool show = StratJournalModule.Settings.Annotations && timeline.HasAnnotationLines
            && TasBridge.Running && !TasBridge.FastForwarding;
        return show ? timeline : null;
    }

    /// Fills `into` with the annotations showing now; false when there are none.
    static bool Active(List<Annotation> into)
    {
        into.Clear();
        Showing()?.ActiveAt(TasBridge.Frame, into);
        return into.Count > 0;
    }

    sealed class WorldLayer : Entity
    {
        static readonly List<Annotation> active = new();

        public WorldLayer()
        {
            Tag = Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
            Depth = Depths.Top;
        }

        public override void Render()
        {
            if (!Active(active)) return;
            foreach (var a in active)
            {
                switch (a.Kind)
                {
                    case ZoneKind:
                        Draw.Rect(a.X, a.Y, a.Width, a.Height, Accent * 0.2f);
                        Draw.HollowRect(a.X, a.Y, a.Width, a.Height, Accent);
                        break;
                    case MarkerKind:
                        // a dot on the spot with a stem on its side, a gap of 2 between them
                        Draw.Rect(a.X - 1, a.Y - 1, 3, 3, Accent);
                        switch (a.Side)
                        {
                            case LabelSide.Below: Draw.Rect(a.X, a.Y + 4, 1, 9, Accent); break;
                            case LabelSide.Left: Draw.Rect(a.X - 12, a.Y, 9, 1, Accent); break;
                            case LabelSide.Right: Draw.Rect(a.X + 4, a.Y, 9, 1, Accent); break;
                            default: Draw.Rect(a.X, a.Y - 12, 1, 9, Accent); break;
                        }
                        break;
                }
            }
        }
    }

    sealed class HudLayer : Entity
    {
        static readonly List<Annotation> active = new();

        public HudLayer()
        {
            Tag = Tags.HUD | Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
        }

        public override void Render()
        {
            if (Scene is not Level level || Showing() is not AnnotationTimeline timeline) return;
            // the section it's in, above the captions
            if (timeline.SectionAt(TasBridge.Frame) is string section)
                Text(section, new Vector2(960, 16), new Vector2(0.5f, 0f), LabelScale, SectionColor);
            float top = 60;
            // the playback speed when it isn't normal, so a slowed part reads as slowed
            if (!TasBridge.Paused && SpeedText(TasBridge.PlaybackSpeed) is string speed)
            {
                Text(speed, new Vector2(960, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
                top += ActiveFont.LineHeight * CaptionScale;
            }
            if (StratJournalManager.Viewing is { Pausing: Pause pause } viewing) top = PauseBar(pause, viewing.PauseProgress, top);
            if (!Active(active)) return;
            // where the next caption of each place goes, from Madeline's side for the last four; NaN
            // before the first of a place whose first caption is centered on it
            float bottom = 1080 - 60, center = float.NaN;
            float above = 0, below = 0, left = float.NaN, right = float.NaN;
            foreach (var a in active)
            {
                var moved = new Vector2(a.X, a.Y) * HudScale;
                float caption = ActiveFont.HeightOf(a.Text) * CaptionScale, label = ActiveFont.HeightOf(a.Text) * LabelScale;
                switch (a.Kind)
                {
                    case TextKind when a.Place == AnnotationPlace.Player:
                        if (level.Tracker.GetEntity<Player>() is not Player player) break;
                        // beside her hitbox; more on the same side go further up above her, else down
                        var feet = player.Position + new Vector2(a.X, a.Y);
                        switch (a.Side)
                        {
                            case LabelSide.Below:
                                Text(a.Text, WorldToHud(level, feet + new Vector2(0, PlayerGap)) + new Vector2(0, below), new Vector2(0.5f, 0f), LabelScale, Color.White);
                                below += label;
                                break;
                            case LabelSide.Left:
                                if (float.IsNaN(left)) left = -label / 2;
                                Text(a.Text, WorldToHud(level, feet + new Vector2(-HitboxHalfWidth - PlayerGap, -HitboxHeight / 2)) + new Vector2(0, left), new Vector2(1f, 0f), LabelScale, Color.White);
                                left += label;
                                break;
                            case LabelSide.Right:
                                if (float.IsNaN(right)) right = -label / 2;
                                Text(a.Text, WorldToHud(level, feet + new Vector2(HitboxHalfWidth + PlayerGap, -HitboxHeight / 2)) + new Vector2(0, right), new Vector2(0f, 0f), LabelScale, Color.White);
                                right += label;
                                break;
                            default:
                                Text(a.Text, WorldToHud(level, feet + new Vector2(0, -HitboxHeight - PlayerGap)) - new Vector2(0, above), new Vector2(0.5f, 1f), LabelScale, Color.White);
                                above += label;
                                break;
                        }
                        break;
                    case FrameCheckerKind:
                        if (a.Text.Length == 0 || a.Window != null && BesideBoxes(level, a.Window, a.Text, a.Side)) break;
                        Text(a.Text, new Vector2(960, bottom), new Vector2(0.5f, 1f), LabelScale, FrameCheckerColor);
                        bottom -= label;
                        break;
                    case TextKind when a.Place == AnnotationPlace.Bottom:
                        Text(a.Text, new Vector2(960, bottom) + moved, new Vector2(0.5f, 1f), CaptionScale, Color.White);
                        bottom -= caption;
                        break;
                    case TextKind when a.Place == AnnotationPlace.Center:
                        if (float.IsNaN(center)) center = 540 - caption / 2;
                        Text(a.Text, new Vector2(960, center) + moved, new Vector2(0.5f, 0f), CaptionScale, Color.White);
                        center += caption;
                        break;
                    case TextKind:
                        Text(a.Text, new Vector2(960, top) + moved, new Vector2(0.5f, 0f), CaptionScale, Color.White);
                        top += caption;
                        break;
                    case MarkerKind when a.Text.Length > 0:
                        // past the stem's end, against it
                        var (at, justify) = a.Side switch
                        {
                            LabelSide.Below => (new Vector2(a.X + 0.5f, a.Y + 14), new Vector2(0.5f, 0f)),
                            LabelSide.Left => (new Vector2(a.X - 13, a.Y + 0.5f), new Vector2(1f, 0.5f)),
                            LabelSide.Right => (new Vector2(a.X + 14, a.Y + 0.5f), new Vector2(0f, 0.5f)),
                            _ => (new Vector2(a.X + 0.5f, a.Y - 13), new Vector2(0.5f, 1f)),
                        };
                        Text(a.Text, WorldToHud(level, at), justify, LabelScale, Accent);
                        break;
                    case ZoneKind when a.Text.Length > 0:
                        // outside the middle of that edge
                        var (edge, from) = a.Side switch
                        {
                            LabelSide.Below => (WorldToHud(level, new Vector2(a.X + a.Width / 2, a.Y + a.Height)) + new Vector2(0, ZoneGap), new Vector2(0.5f, 0f)),
                            LabelSide.Left => (WorldToHud(level, new Vector2(a.X, a.Y + a.Height / 2)) - new Vector2(ZoneGap, 0), new Vector2(1f, 0.5f)),
                            LabelSide.Right => (WorldToHud(level, new Vector2(a.X + a.Width, a.Y + a.Height / 2)) + new Vector2(ZoneGap, 0), new Vector2(0f, 0.5f)),
                            _ => (WorldToHud(level, new Vector2(a.X + a.Width / 2, a.Y)) - new Vector2(0, ZoneGap), new Vector2(0.5f, 1f)),
                        };
                        Text(a.Text, edge, from, LabelScale, Accent);
                        break;
                }
            }
        }
    }

    // Madeline's hitbox around her position (bottom center)
    const float HitboxHalfWidth = 4, HitboxHeight = 11, BoxGap = 8, ZoneGap = 4, PlayerGap = 5;
    // HUD pixels per game pixel
    const float HudScale = 6;

    /// Where Frame Checker's overlay draws an end in the room: Madeline's hitbox at the rounded position.
    public static (Vector2 TopLeft, Vector2 BottomRight) EndBox(float x, float y)
    {
        (x, y) = (MathF.Round(x), MathF.Round(y));
        return (new Vector2(x - HitboxHalfWidth, y - HitboxHeight), new Vector2(x + HitboxHalfWidth, y));
    }

    /// A check's text on one side of where its range's values end the line: the hitboxes Frame
    /// Checker's overlay draws there. False when no value has an end to draw beside.
    static bool BesideBoxes(Level level, FrameWindow window, string text, LabelSide side)
    {
        float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
        foreach (var end in window.Ends)
        {
            if (end is not { } at) continue;
            var (topLeft, bottomRight) = EndBox(at.X, at.Y);
            (left, right) = (Math.Min(left, topLeft.X), Math.Max(right, bottomRight.X));
            (top, bottom) = (Math.Min(top, topLeft.Y), Math.Max(bottom, bottomRight.Y));
        }
        if (left > right) return false;
        float middleX = (left + right) / 2, middleY = (top + bottom) / 2;
        var (position, justify) = side switch
        {
            LabelSide.Below => (WorldToHud(level, new Vector2(middleX, bottom)) + new Vector2(0, BoxGap), new Vector2(0.5f, 0f)),
            LabelSide.Left => (WorldToHud(level, new Vector2(left, middleY)) - new Vector2(BoxGap, 0), new Vector2(1f, 0.5f)),
            LabelSide.Right => (WorldToHud(level, new Vector2(right, middleY)) + new Vector2(BoxGap, 0), new Vector2(0f, 0.5f)),
            _ => (WorldToHud(level, new Vector2(middleX, top)) - new Vector2(0, BoxGap), new Vector2(0.5f, 1f)),
        };
        Text(text, position, justify, LabelScale, FrameCheckerColor);
        return true;
    }

    static Language pausedLanguage;
    static string pausedText;

    /// "Paused", a bar filling until playback goes on, and the pause's own words under it; returns
    /// where the captions below it start.
    static float PauseBar(Pause pause, float progress, float top)
    {
        const float width = 360, height = 10;
        if (pausedLanguage != Dialog.Language) (pausedLanguage, pausedText) = (Dialog.Language, Dialog.Clean(DialogIds.JournalPausedId));
        Text(pausedText, new Vector2(960, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
        float y = top + ActiveFont.LineHeight * CaptionScale + 6;
        Draw.Rect(960 - width / 2 - 2, y - 2, width + 4, height + 4, Color.Black * 0.7f);
        Draw.Rect(960 - width / 2, y, width * progress, height, Color.White);
        y += height + 12;
        if (pause.Text.Length > 0)
        {
            Text(pause.Text, new Vector2(960, y), new Vector2(0.5f, 0f), CaptionScale, Color.White);
            y += ActiveFont.HeightOf(pause.Text) * CaptionScale;
        }
        return y + 8;
    }

    static float speedShown = 1f;
    static string speedText;

    // "0.25x", made again only when the speed changes; null at normal speed
    static string SpeedText(float speed)
    {
        if (Math.Abs(speed - 1f) < 0.001f) return null;
        if (speed != speedShown || speedText == null) (speedShown, speedText) = (speed, speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x");
        return speedText;
    }

    static void Text(string text, Vector2 at, Vector2 justify, float scale, Color color) =>
        ActiveFont.DrawOutline(text, at, justify, Vector2.One * scale, color, Stroke, Color.Black);

    /// A world position on the HUD, scaled the way Level.Render scales the room onto the screen.
    public static Vector2 WorldToHud(Level level, Vector2 world)
    {
        var size = new Vector2(320f, 180f);
        var zoomed = size / level.ZoomTarget;
        var focus = level.ZoomTarget != 1f ? (level.ZoomFocusPoint - zoomed / 2f) / (size - zoomed) * size : Vector2.Zero;
        float scale = level.Zoom * ((320f - level.ScreenPadding * 2f) / 320f);
        var padding = new Vector2(level.ScreenPadding, level.ScreenPadding * 9f / 16f);
        var p = ((level.Camera.CameraToScreen(world) - focus) * scale + focus + padding) * 6f;
        if (SaveData.Instance?.Assists.MirrorMode == true) p.X = 1920f - p.X;
        return p;
    }
}
