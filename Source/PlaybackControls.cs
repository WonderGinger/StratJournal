using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The viewer's keys and mouse while the journal plays a strat (never for a TAS run from Studio):
/// play and pause, a frame either way, slower speeds, restart, stop, and seeking on the bar. What
/// they do to the playback is the Viewing's.
public static class PlaybackControls
{
    // updates the bar stays up after the last input, while playing
    const int ShowFor = 120;
    // updates after the last step back before seeking, so held steps seek once
    const int StepBackWait = 12;

    public static int StepBackPending { get; private set; }
    /// Dragging along the bar, and the frame under the mouse.
    public static bool Dragging { get; private set; }
    public static int DragFrame { get; private set; }
    /// Where the bar's track is, in the HUD, set by the bar as it draws.
    public static Rectangle Track { get; set; }
    /// Where the bar's author-timing toggle is (on while Viewing.AuthorTiming), set by the bar.
    public static Rectangle Toggle { get; set; }

    public static bool BarShown => Dragging || Viewing is not { Playing: true, SeekingTo: null } || idle < ShowFor;

    static Viewing Viewing => StratJournalManager.Viewing;

    static KeyRepeat stepForward, stepBack;
    // updates since the viewer last did anything
    static int idle, backWait;
    static bool mouseSaved, mouseWasVisible;

    /// A viewing began.
    public static void Began()
    {
        if (!mouseSaved) (mouseSaved, mouseWasVisible) = (true, Engine.Instance.IsMouseVisible);
        (StepBackPending, Dragging, idle) = (0, false, 0);
    }

    public static void Ended()
    {
        (StepBackPending, Dragging) = (0, false);
        if (mouseSaved) Engine.Instance.IsMouseVisible = mouseWasVisible;
        mouseSaved = false;
    }

    /// First in an update while a strat plays: true when the viewer stops it, restarts it or plays
    /// from here.
    public static bool Leaves()
    {
        GhostFrames.Record();
        // the mouse picks frames on the bar
        Engine.Instance.IsMouseVisible = true;
        idle++;
        if (RealInput.Changed || RealInput.MouseMoved) idle = 0;

        var settings = StratJournalModule.Settings;
        bool seeking = Viewing.SeekingTo != null;
        // Play From Here's combo goes before Stop and Restart, as it may have their button in it; as
        // a single key it goes after them, so a key they share stays theirs
        if (!seeking && RealInput.ComboPressed(settings.PlaybackPlayFromHere, atLeast: 2)) StratJournalManager.PlayFromHere();
        else if (RealInput.Pressed(settings.PlaybackStop) || RealInput.KeyPressed(Keys.Escape)) StratJournalManager.Stop();
        else if (RealInput.Pressed(settings.PlaybackRestart)) StratJournalManager.Watch(StratJournalManager.Watching);
        else if (!seeking && RealInput.ComboPressed(settings.PlaybackPlayFromHere)) StratJournalManager.PlayFromHere();
        else return false;
        return true;
    }

    /// The rest, not while a seek is on its way.
    public static void Update()
    {
        var settings = StratJournalModule.Settings;
        if (RealInput.Pressed(settings.PlaybackPlayPause)) Viewing.PlayOrPause();
        if (RealInput.Pressed(settings.PlaybackFaster)) ChangeSpeed(-1);
        if (RealInput.Pressed(settings.PlaybackSlower)) ChangeSpeed(1);
        if (stepForward.Update(RealInput.Down(settings.PlaybackStepForward))) Viewing.StepForward();
        if (stepBack.Update(RealInput.Down(settings.PlaybackStepBack)) && StratJournalManager.CanSeek)
        {
            Viewing.Pause();
            StepBackPending++;
            backWait = 0;
        }
        if (StepBackPending > 0 && !stepBack.Held && ++backWait >= StepBackWait)
        {
            int to = TasBridge.Played - StepBackPending;
            StepBackPending = 0;
            Viewing.SeekTo(to);
            return;
        }
        if (!VariationPicker.Update()) UpdateMouse();
    }

    static void ChangeSpeed(int by)
    {
        if (Viewing.ChangeSpeed(by)) Audio.Play(SFX.ui_main_roll_up);
    }

    static void UpdateMouse()
    {
        var at = RealInput.MousePosition;
        if (BarShown && !Dragging && RealInput.LeftPressed && Toggle.Contains((int)at.X, (int)at.Y))
        {
            Audio.Play(Viewing.AuthorTiming ? SFX.ui_main_button_toggle_off : SFX.ui_main_button_toggle_on);
            Viewing.ToggleAuthorTiming();
            return;
        }
        if (!Dragging && OverBar(at) && RealInput.LeftPressed && StratJournalManager.CanSeek)
        {
            Dragging = true;
            Viewing.Scrub();
        }
        if (!Dragging) return;
        DragFrame = FrameAt(at.X);
        if (RealInput.LeftDown) return;
        Dragging = false;
        // scrubbing lands paused
        Viewing.SeekTo(DragFrame);
    }

    /// Whether a point of the HUD is on the bar's track (or near enough to grab it).
    public static bool OverBar(Vector2 at)
    {
        var track = Track;
        return BarShown && track.Width > 0 && at.X >= track.Left - 10 && at.X <= track.Right + 10
            && at.Y >= track.Top - 24 && at.Y <= track.Bottom + 24;
    }

    /// The frame at a point along the bar's track.
    static int FrameAt(float x)
    {
        var track = Track;
        if (track.Width <= 0) return 1;
        float along = Math.Clamp((x - track.Left) / track.Width, 0f, 1f);
        return Math.Max(1, (int)MathF.Round(along * TasBridge.TotalFrames));
    }
}
