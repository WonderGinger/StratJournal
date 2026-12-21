using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The strip along the bottom while the journal plays a strat: the strat's frames as a track, where
/// its sections start, its texts show and its checked inputs play, where playback is, the state and speed, and the controls with the
/// player's own button icons. It hides itself while playing untouched (PlaybackControls.BarShown).
/// Drawn with rectangles and the game's font and icons only.
public sealed class PlaybackBar : Entity
{
    const float BarHeight = 120f, TrackLeft = 260f, TrackRight = 1660f, TrackHeight = 10f;
    const float TrackY = 1080f - 78f, HintY = 1080f - 30f, TextScale = 0.5f, HintScale = 0.45f, IconScale = 0.5f;
    static readonly Color Panel = Color.Black * 0.6f, TrackColor = Color.White * 0.25f, PlayedColor = Color.White * 0.65f,
        CheckColor = AnnotationLayers.FrameCheckerColor, SectionColor = AnnotationLayers.SectionColor, TextColor = Color.White * 0.8f, Head = Color.White, Faint = Color.White * 0.6f;

    float alpha;
    // text rebuilt only when what it shows changes
    string language, playing, paused, seeking, frameLabel, speed, authorTiming, playPause, restart, stop, playFromHere;
    readonly CachedNumber frameText = new(), dragText = new(), backText = new();

    public PlaybackBar()
    {
        Tag = Tags.HUD | Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
        PlaybackControls.Track = new Rectangle((int)TrackLeft, (int)TrackY, (int)(TrackRight - TrackLeft), (int)TrackHeight);
    }

    public override void Render()
    {
        bool watching = StratJournalManager.Watching != null && (TasBridge.Running || PlaybackControls.SeekingTo != null);
        alpha = Calc.Approach(alpha, watching && PlaybackControls.BarShown ? 1f : 0f, Engine.RawDeltaTime * 5f);
        if (alpha <= 0f || !watching) return;
        Labels();

        Draw.Rect(0f, 1080f - BarHeight, 1920f, BarHeight, Panel * alpha);
        int total = Math.Max(1, TasBridge.TotalFrames), played = PlaybackControls.SeekingTo ?? TasBridge.Played;
        float width = TrackRight - TrackLeft;
        float X(int frame) => TrackLeft + width * Math.Clamp(frame, 0, total) / total;

        // the track; on it the checked inputs' frames, above it when texts show (a gap between
        // ones that touch), across it where sections start; what's played, and the playhead
        Draw.Rect(TrackLeft, TrackY, width, TrackHeight, TrackColor * alpha);
        var annotations = StratJournalManager.Timeline.Annotations;
        for (int i = 0; i < annotations.Count; i++)
            switch (annotations[i])
            {
                case { Kind: FrameCheckerKind } a:
                    Draw.Rect(X(a.Anchor), TrackY, Math.Max(2f, X(a.Anchor + a.CheckedFrames) - X(a.Anchor)), TrackHeight, CheckColor * 0.9f * alpha);
                    break;
                case { Kind: TextKind } a:
                    Draw.Rect(X(a.Start), TrackY - 7f, Math.Max(2f, X(a.End) - X(a.Start) - 2f), 4f, TextColor * alpha);
                    break;
            }
        var sections = StratJournalManager.Timeline.Sections;
        for (int i = 0; i < sections.Count; i++)
            Draw.Rect(X(sections[i].Frame) - 1f, TrackY - 12f, 2f, TrackHeight + 16f, SectionColor * alpha);
        Draw.Rect(TrackLeft, TrackY + TrackHeight / 2f - 1f, X(played) - TrackLeft, 2f, PlayedColor * alpha);
        Draw.Rect(X(played) - 2f, TrackY - 8f, 4f, TrackHeight + 16f, Head * alpha);

        if (PlaybackControls.Dragging)
        {
            float x = X(PlaybackControls.DragFrame);
            Draw.Rect(x - 1f, TrackY - 14f, 2f, TrackHeight + 28f, CheckColor * alpha);
            ActiveFont.Draw(dragText.Of(PlaybackControls.DragFrame), new Vector2(x, TrackY - 18f), new Vector2(0.5f, 1f), Vector2.One * TextScale, Color.White * alpha);
        }
        if (PlaybackControls.StepBackPending > 0)
            ActiveFont.Draw(backText.Of(-PlaybackControls.StepBackPending), new Vector2(X(played), TrackY - 18f), new Vector2(0.5f, 1f), Vector2.One * TextScale, Faint * alpha);

        // left: the state and speed; right: the frame
        string state = PlaybackControls.SeekingTo != null ? seeking : PlaybackControls.Playing ? playing : paused;
        ActiveFont.Draw(state, new Vector2(40f, TrackY + TrackHeight / 2f), new Vector2(0f, 0.5f), Vector2.One * TextScale, Color.White * alpha);
        ActiveFont.Draw(SpeedText(), new Vector2(40f + 130f, TrackY + TrackHeight / 2f), new Vector2(0f, 0.5f), Vector2.One * TextScale, Faint * alpha);
        ActiveFont.Draw(frameText.Of(played, total), new Vector2(TrackRight + 30f, TrackY + TrackHeight / 2f), new Vector2(0f, 0.5f), Vector2.One * TextScale, Faint * alpha);

        AuthorTiming();
        Hints();
    }

    // bottom left, for a strat with `# @Speed` or `# @Pause`: a box, filled while the author's
    // timing plays (PlaybackControls.ViewerMode is off), and its label; clicking it toggles
    void AuthorTiming()
    {
        if (!StratJournalManager.HasAuthorTiming) { PlaybackControls.Toggle = default; return; }
        const float x = 40f, box = 22f;
        float labelWidth = ActiveFont.Measure(authorTiming).X * HintScale;
        var area = new Rectangle((int)x - 6, (int)(HintY - box / 2f) - 6, (int)(box + 10f + labelWidth) + 12, (int)box + 12);
        PlaybackControls.Toggle = area;
        var mouse = RealInput.MousePosition;
        bool hover = area.Contains((int)mouse.X, (int)mouse.Y);
        Draw.HollowRect(x, HintY - box / 2f, box, box, (hover ? Color.White : Faint) * alpha);
        if (!PlaybackControls.ViewerMode) Draw.Rect(x + 5f, HintY - box / 2f + 5f, box - 10f, box - 10f, CheckColor * alpha);
        ActiveFont.Draw(authorTiming, new Vector2(x + box + 10f, HintY), new Vector2(0f, 0.5f), Vector2.One * HintScale, (hover ? Color.White : Faint) * alpha);
    }

    float shownSpeed = -1f;
    string speedText = "";

    // the speed playing: the viewer's, or the author's `# @Speed` in force (none while fast-forwarding)
    string SpeedText()
    {
        if (PlaybackControls.ViewerMode) return PlaybackControls.SpeedNames[PlaybackControls.SpeedIndex];
        if (TasBridge.FastForwarding || PlaybackControls.SeekingTo != null || !TasBridge.Playing) return "";
        float now = TasBridge.PlaybackSpeed;
        if (now == shownSpeed) return speedText;
        shownSpeed = now;
        int index = Array.IndexOf(Speeds, now);
        return speedText = index >= 0 ? PlaybackControls.SpeedNames[index] : now.ToString("0.##", CultureInfo.InvariantCulture) + "x";
    }

    static readonly float[] Speeds = { 1f, 0.5f, 0.25f, 0.125f };

    // the controls along the bottom, each with the player's own icon for its binding
    void Hints()
    {
        FindIcons();
        float x = TrackLeft;
        x = Hint(x, playPause, 0);
        x = Hint(x, frameLabel, 1, 2);
        x = Hint(x, speed, 3, 4);
        x = Hint(x, restart, 5);
        x = Hint(x, stop, 6);
        Hint(x, playFromHere, 7);
    }

    // nothing for a control with no binding on the device in use
    float Hint(float x, string label, int first, int second = -1)
    {
        float start = x;
        x = Icons(x, icons[first]);
        if (second >= 0) x = Icons(x, icons[second]);
        if (x == start) return x;
        ActiveFont.Draw(label, new Vector2(x + 6f, HintY), new Vector2(0f, 0.5f), Vector2.One * HintScale, Faint * alpha);
        return x + 6f + ActiveFont.Measure(label).X * HintScale + 40f;
    }

    // a binding's icons, with a + between a combo's
    float Icons(float x, List<MTexture> binding)
    {
        for (int i = 0; i < binding.Count; i++)
        {
            if (i > 0)
            {
                ActiveFont.Draw("+", new Vector2(x, HintY), new Vector2(0f, 0.5f), Vector2.One * HintScale, Faint * alpha);
                x += ActiveFont.Measure('+').X * HintScale + 4f;
            }
            binding[i].DrawJustified(new Vector2(x, HintY), new Vector2(0f, 0.5f), Color.White * alpha, IconScale);
            x += binding[i].Width * IconScale + 4f;
        }
        return x;
    }

    // each binding's icons (its first key or button; all of them for a combo, held together),
    // looked up again when the input device changes or now and then (the player may rebind), not
    // every frame. They come from the bindings' own lists: while it plays, CelesteTAS empties
    // mods' buttons and has the game show controller prompts.
    readonly List<MTexture>[] icons = { new(), new(), new(), new(), new(), new(), new(), new() };
    const int IconsFor = 60;
    bool iconsForPad;
    int iconsAge = IconsFor;

    void FindIcons()
    {
        if (iconsForPad == RealInput.PadInUse && ++iconsAge < IconsFor) return;
        (iconsForPad, iconsAge) = (RealInput.PadInUse, 0);
        var s = StratJournalModule.Settings;
        var bindings = new[] { s.PlaybackPlayPause, s.PlaybackStepBack, s.PlaybackStepForward, s.PlaybackFaster, s.PlaybackSlower, s.PlaybackRestart, s.PlaybackStop, s.PlaybackPlayFromHere };
        for (int i = 0; i < icons.Length; i++)
        {
            icons[i].Clear();
            if (bindings[i] is not ButtonBinding b) continue;
            int bound = iconsForPad ? b.Buttons.Count : b.Keys.Count;
            if (b != s.PlaybackPlayFromHere) bound = Math.Min(bound, 1);
            for (int j = 0; j < bound; j++)
                if ((iconsForPad ? Input.GuiSingleButton(b.Buttons[j], Input.PrefixMode.Attached, null) : Input.GuiKey(b.Keys[j], null)) is MTexture icon)
                    icons[i].Add(icon);
        }
    }

    void Labels()
    {
        if (language == Dialog.Language?.Id) return;
        language = Dialog.Language?.Id;
        playing = Dialog.Clean(DialogIds.PlayingId);
        paused = Dialog.Clean(DialogIds.JournalPausedId);
        seeking = "...";
        frameLabel = Dialog.Clean(DialogIds.FrameId);
        speed = Dialog.Clean(DialogIds.SpeedId);
        authorTiming = Dialog.Clean(DialogIds.AuthorTimingId);
        playPause = Dialog.Clean(DialogIds.PlayPauseId);
        restart = Dialog.Clean(DialogIds.RestartId);
        stop = Dialog.Clean(DialogIds.StopId);
        playFromHere = Dialog.Clean(DialogIds.PlayFromHereId);
    }

    // a number's text, made again only when the number changes
    sealed class CachedNumber
    {
        int a = int.MinValue, b = int.MinValue;
        string text = "";

        public string Of(int value) => Of(value, int.MinValue);

        public string Of(int value, int of)
        {
            if (value == a && of == b) return text;
            (a, b) = (value, of);
            text = of == int.MinValue ? value.ToString(CultureInfo.InvariantCulture)
                : value.ToString(CultureInfo.InvariantCulture) + " / " + of.ToString(CultureInfo.InvariantCulture);
            return text;
        }
    }
}
