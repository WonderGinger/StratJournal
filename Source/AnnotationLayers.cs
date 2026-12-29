using System;
using System.Collections.Generic;
using System.Globalization;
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
    public static readonly int OnEveryFrame = Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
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
            Tag = OnEveryFrame;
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
                        Draw.Rect(a.X - 1, a.Y - 1, 3, 3, Accent);
                        var stem = a.Side switch
                        {
                            LabelSide.Below => new Rectangle((int)a.X, (int)a.Y + 4, 1, 9),
                            LabelSide.Left => new Rectangle((int)a.X - 12, (int)a.Y, 9, 1),
                            LabelSide.Right => new Rectangle((int)a.X + 4, (int)a.Y, 9, 1),
                            _ => new Rectangle((int)a.X, (int)a.Y - 12, 1, 9),
                        };
                        Draw.Rect(stem, Accent);
                        break;
                }
            }
        }
    }

    sealed class HudLayer : Entity
    {
        const float Middle = 1920 / 2f, ScreenHeight = 1080, SectionTop = 16, CaptionsTop = 60, CaptionsBottom = ScreenHeight - 60;
        static readonly List<Annotation> active = new();
        static readonly CachedText<float> speedText = new(Speed);

        float top, bottom, center;
        // by LabelSide
        readonly float[] besidePlayer = new float[4];

        public HudLayer()
        {
            Tag = Tags.HUD | OnEveryFrame;
        }

        public override void Render()
        {
            if (Scene is not Level level || Showing() is not AnnotationTimeline timeline) return;
            (top, bottom, center) = (CaptionsTop, CaptionsBottom, float.NaN);
            Array.Fill(besidePlayer, float.NaN);
            if (timeline.SectionAt(TasBridge.Frame) is string section)
                Text(section, new Vector2(Middle, SectionTop), new Vector2(0.5f, 0f), LabelScale, SectionColor);
            PlaybackSpeed();
            if (StratJournalManager.Viewing is { Pausing: Pause pause } viewing) PauseBar(pause, viewing.PauseProgress);
            if (!Active(active)) return;
            foreach (var a in active)
                switch (a.Kind)
                {
                    case TextKind when a.Place == AnnotationPlace.Player: BesidePlayer(level, a); break;
                    case TextKind: Caption(a); break;
                    case CheckKind: Check(level, a); break;
                    case MarkerKind: Label(a, Beside(level, a.X - 13, a.Y - 13, a.X + 14, a.Y + 14, a.Side)); break;
                    case ZoneKind: Label(a, Beside(level, a.X, a.Y, a.X + a.Width, a.Y + a.Height, a.Side, ZoneGap)); break;
                }
        }

        void PlaybackSpeed()
        {
            if (TasBridge.Paused || Math.Abs(TasBridge.PlaybackSpeed - 1f) < 0.001f) return;
            Text(speedText.Of(TasBridge.PlaybackSpeed), new Vector2(Middle, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
            top += ActiveFont.LineHeight * CaptionScale;
        }

        static string language, paused;

        void PauseBar(Pause pause, float progress)
        {
            const float width = 360, height = 10;
            if (language != Dialog.Language.Id) (language, paused) = (Dialog.Language.Id, Dialog.Clean(DialogIds.JournalPausedId));
            Text(paused, new Vector2(Middle, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
            top += ActiveFont.LineHeight * CaptionScale + 6;
            Draw.Rect(Middle - width / 2 - 2, top - 2, width + 4, height + 4, Color.Black * 0.7f);
            Draw.Rect(Middle - width / 2, top, width * progress, height, Color.White);
            top += height + 12;
            if (pause.Text.Length > 0)
            {
                Text(pause.Text, new Vector2(Middle, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
                top += ActiveFont.HeightOf(pause.Text) * CaptionScale;
            }
            top += 8;
        }

        void Caption(Annotation a)
        {
            float height = ActiveFont.HeightOf(a.Text) * CaptionScale;
            var moved = new Vector2(a.X, a.Y) * HudScale;
            switch (a.Place)
            {
                case AnnotationPlace.Bottom:
                    Text(a.Text, new Vector2(Middle, bottom) + moved, new Vector2(0.5f, 1f), CaptionScale, Color.White);
                    bottom -= height;
                    break;
                case AnnotationPlace.Center:
                    if (float.IsNaN(center)) center = (ScreenHeight - height) / 2;
                    Text(a.Text, new Vector2(Middle, center) + moved, new Vector2(0.5f, 0f), CaptionScale, Color.White);
                    center += height;
                    break;
                default:
                    Text(a.Text, new Vector2(Middle, top) + moved, new Vector2(0.5f, 0f), CaptionScale, Color.White);
                    top += height;
                    break;
            }
        }

        void BesidePlayer(Level level, Annotation a)
        {
            if (level.Tracker.GetEntity<Player>() is not Player player) return;
            var (topLeft, bottomRight) = Hitbox(player.Position + new Vector2(a.X, a.Y));
            var (at, justify) = Beside(level, topLeft.X - PlayerGap, topLeft.Y - PlayerGap, bottomRight.X + PlayerGap, bottomRight.Y + PlayerGap, a.Side);
            float height = ActiveFont.HeightOf(a.Text) * LabelScale;
            bool sideways = a.Side is LabelSide.Left or LabelSide.Right;
            if (sideways) justify.Y = 0f;
            ref float stacked = ref besidePlayer[(int)a.Side];
            if (float.IsNaN(stacked)) stacked = sideways ? -height / 2 : 0;
            Text(a.Text, at + new Vector2(0, a.Side == LabelSide.Above ? -stacked : stacked), justify, LabelScale, Color.White);
            stacked += height;
        }

        void Check(Level level, Annotation a)
        {
            if (a.Text.Length == 0) return;
            if (a.Ends is { Count: > 0 })
            {
                Label(a, BesideBoxes(level, a), FrameCheckerColor);
                return;
            }
            Text(a.Text, new Vector2(Middle, bottom), new Vector2(0.5f, 1f), LabelScale, FrameCheckerColor);
            bottom -= ActiveFont.HeightOf(a.Text) * LabelScale;
        }

        static void Label(Annotation a, (Vector2 At, Vector2 Justify) where) => Label(a, where, Accent);

        static void Label(Annotation a, (Vector2 At, Vector2 Justify) where, Color color)
        {
            if (a.Text.Length > 0) Text(a.Text, where.At, where.Justify, LabelScale, color);
        }
    }

    // the player's hitbox, then gaps: in HUD pixels, but the player's in game pixels
    const float HitboxHalfWidth = 4, HitboxHeight = 11, BoxGap = 8, ZoneGap = 4, PlayerGap = 5;
    const float HudScale = 6;

    static (Vector2 TopLeft, Vector2 BottomRight) Hitbox(Vector2 feet) =>
        (new Vector2(feet.X - HitboxHalfWidth, feet.Y - HitboxHeight), new Vector2(feet.X + HitboxHalfWidth, feet.Y));

    /// The box Frame Checker's overlay draws for a value: Madeline's hitbox at the rounded position.
    public static (Vector2 TopLeft, Vector2 BottomRight) EndBox(float x, float y) => Hitbox(new Vector2(MathF.Round(x), MathF.Round(y)));

    static (Vector2 At, Vector2 Justify) BesideBoxes(Level level, Annotation check)
    {
        Vector2 topLeft = new(float.MaxValue), bottomRight = new(float.MinValue);
        foreach (var (_, x, y) in check.Ends)
        {
            var box = EndBox(x, y);
            (topLeft, bottomRight) = (Vector2.Min(topLeft, box.TopLeft), Vector2.Max(bottomRight, box.BottomRight));
        }
        return Beside(level, topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y, check.Side, BoxGap);
    }

    /// Where a label goes on one side of a box in the room, `gap` HUD pixels from the middle of that edge.
    static (Vector2 At, Vector2 Justify) Beside(Level level, float left, float top, float right, float bottom, LabelSide side, float gap = 0)
    {
        float middleX = (left + right) / 2, middleY = (top + bottom) / 2;
        return side switch
        {
            LabelSide.Below => (WorldToHud(level, new Vector2(middleX, bottom)) + new Vector2(0, gap), new Vector2(0.5f, 0f)),
            LabelSide.Left => (WorldToHud(level, new Vector2(left, middleY)) - new Vector2(gap, 0), new Vector2(1f, 0.5f)),
            LabelSide.Right => (WorldToHud(level, new Vector2(right, middleY)) + new Vector2(gap, 0), new Vector2(0f, 0.5f)),
            _ => (WorldToHud(level, new Vector2(middleX, top)) - new Vector2(0, gap), new Vector2(0.5f, 1f)),
        };
    }

    public static string Speed(float speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";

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
