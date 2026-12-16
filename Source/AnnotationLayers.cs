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
    static readonly Color Accent = Calc.HexToColor("ffd84a"), SectionColor = Calc.HexToColor("a0c4ff"),
        FrameCheckerColor = Calc.HexToColor("8be9c8");
    const float CaptionScale = 0.7f, LabelScale = 0.5f, Stroke = 2f;

    public static void AddTo(Level level)
    {
        level.Add(new WorldLayer());
        level.Add(new HudLayer());
        level.Add(new PlaybackGhost());
        level.Add(new PlaybackBar());
    }

    /// The playing TAS's timeline, when it's a strat (it has #@ lines) and annotations are on.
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
                        // a dot on the spot with a stem above it
                        Draw.Rect(a.X - 1, a.Y - 1, 3, 3, Accent);
                        Draw.Rect(a.X, a.Y - 12, 1, 9, Accent);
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
            if (StratJournalManager.Pausing is Pause pause) top = PauseBar(pause, StratJournalManager.PauseProgress, top);
            if (!Active(active)) return;
            float line = ActiveFont.LineHeight * CaptionScale, label = ActiveFont.LineHeight * LabelScale;
            float bottom = 1080 - 60, center = 540, head = 0;
            foreach (var a in active)
            {
                switch (a.Kind)
                {
                    case TextKind when a.Place == AnnotationPlace.Player:
                        if (level.Tracker.GetEntity<Player>() is not Player player) break;
                        Text(a.Text, WorldToHud(level, player.Position + new Vector2(0, -16)) - new Vector2(0, head), new Vector2(0.5f, 1f), LabelScale, Color.White);
                        head += label;
                        break;
                    case FrameCheckerKind:
                        if (a.Window != null) { WindowInRoom(level, a.Window, a.Text); break; }
                        Text(a.Text, new Vector2(960, bottom), new Vector2(0.5f, 1f), LabelScale, FrameCheckerColor);
                        bottom -= label;
                        break;
                    case TextKind when a.Place == AnnotationPlace.Bottom:
                        Text(a.Text, new Vector2(960, bottom), new Vector2(0.5f, 1f), CaptionScale, Color.White);
                        bottom -= line;
                        break;
                    case TextKind when a.Place == AnnotationPlace.Center:
                        Text(a.Text, new Vector2(960, center), new Vector2(0.5f, 0.5f), CaptionScale, Color.White);
                        center += line;
                        break;
                    case TextKind:
                        Text(a.Text, new Vector2(960, top), new Vector2(0.5f, 0f), CaptionScale, Color.White);
                        top += line;
                        break;
                    case MarkerKind when a.Text.Length > 0:
                        Text(a.Text, WorldToHud(level, new Vector2(a.X, a.Y - 13)), new Vector2(0.5f, 1f), LabelScale, Accent);
                        break;
                    case ZoneKind when a.Text.Length > 0:
                        Text(a.Text, WorldToHud(level, new Vector2(a.X, a.Y)) - new Vector2(0, 4), new Vector2(0f, 1f), LabelScale, Accent);
                        break;
                }
            }
        }
    }

    const float PlayerHeight = 11;

    /// A range's window where it plays out: `text` above where its values end the line (Frame
    /// Checker's own overlay draws the hitboxes there).
    static void WindowInRoom(Level level, FrameWindow window, string text)
    {
        if (text.Length == 0) return;
        float sumX = 0, top = float.MaxValue;
        int ends = 0;
        foreach (var end in window.Ends)
        {
            if (end is not { } at) continue;
            sumX += MathF.Round(at.X);
            top = Math.Min(top, MathF.Round(at.Y) - PlayerHeight);
            ends++;
        }
        if (ends == 0) return;
        Text(text, WorldToHud(level, new Vector2(sumX / ends, top)) - new Vector2(0, 8), new Vector2(0.5f, 1f), LabelScale, FrameCheckerColor);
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
            y += ActiveFont.LineHeight * CaptionScale;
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
