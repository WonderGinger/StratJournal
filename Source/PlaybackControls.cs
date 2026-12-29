using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StratJournal;

public static class PlaybackControls
{
    const int FramesShownAfterInput = 120;
    const int FramesToGatherSteps = 12;

    public static int StepBackPending { get; private set; }
    public static bool Dragging { get; private set; }
    public static int DragFrame { get; private set; }
    public static Rectangle Track { get; set; }
    public static Rectangle Toggle { get; set; }

    public static bool BarShown => Dragging || Viewing is not { Playing: true, SeekingTo: null } || idle < FramesShownAfterInput;

    static Viewing Viewing => StratWatch.Viewing;

    static KeyRepeat stepForward, stepBack;
    static int idle, backWait;
    static bool mouseSaved, mouseWasVisible;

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

    public static bool Leaves()
    {
        Engine.Instance.IsMouseVisible = true;
        idle++;
        if (RealInput.Changed || RealInput.MouseMoved) idle = 0;

        var settings = StratJournalModule.Settings;
        bool seeking = Viewing.SeekingTo != null;
        // a combo goes first, as it may have Stop's or Restart's button in it; a key they share stays theirs
        if (!seeking && RealInput.ComboPressed(settings.PlaybackPlayFromHere, atLeast: 2)) StratWatch.PlayFromHere();
        else if (RealInput.Pressed(settings.PlaybackStop) || RealInput.KeyPressed(Keys.Escape)) StratWatch.Stop();
        else if (RealInput.Pressed(settings.PlaybackRestart)) StratWatch.Watch(StratWatch.Watching);
        else if (!seeking && RealInput.ComboPressed(settings.PlaybackPlayFromHere)) StratWatch.PlayFromHere();
        else return false;
        return true;
    }

    public static void Update()
    {
        var settings = StratJournalModule.Settings;
        if (RealInput.Pressed(settings.PlaybackPlayPause)) Viewing.PlayOrPause();
        if (RealInput.Pressed(settings.PlaybackFaster)) ChangeSpeed(-1);
        if (RealInput.Pressed(settings.PlaybackSlower)) ChangeSpeed(1);
        if (stepForward.Update(RealInput.Down(settings.PlaybackStepForward))) Viewing.StepForward();
        if (stepBack.Update(RealInput.Down(settings.PlaybackStepBack)) && StratWatch.CanSeek)
        {
            Viewing.Pause();
            StepBackPending++;
            backWait = 0;
        }
        if (StepBackPending > 0 && !stepBack.Held && ++backWait >= FramesToGatherSteps)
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
        if (!Dragging && OverBar(at) && RealInput.LeftPressed && StratWatch.CanSeek)
        {
            Dragging = true;
            Viewing.Scrub();
        }
        if (!Dragging) return;
        DragFrame = FrameAt(at.X);
        if (RealInput.LeftDown) return;
        Dragging = false;
        Viewing.SeekTo(DragFrame);
    }

    public static bool OverBar(Vector2 at)
    {
        var track = Track;
        return BarShown && track.Width > 0 && at.X >= track.Left - 10 && at.X <= track.Right + 10
            && at.Y >= track.Top - 24 && at.Y <= track.Bottom + 24;
    }

    static int FrameAt(float x)
    {
        var track = Track;
        if (track.Width <= 0) return 1;
        float along = Math.Clamp((x - track.Left) / track.Width, 0f, 1f);
        return Math.Max(1, (int)MathF.Round(along * TasBridge.TotalFrames));
    }
}
