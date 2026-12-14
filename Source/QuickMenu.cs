using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The quick menu: its key opens the strats near the player over the paused level, nearest first,
/// then Search. Pressed during a TAS, it stops the TAS first. Pressed again, it closes the menu.
public static class QuickMenu
{
    // a stopped TAS takes a frame or two to let go of the level
    const int StopWait = 30;

    static TextMenu menu;
    static Level paused;
    static bool keyWasDown;
    static int waiting = -1;

    /// Once per game update, from the manager's Engine.Update hook. The key is read from the
    /// keyboard and pad themselves: during a TAS the game's input holds the TAS's inputs.
    public static void Update()
    {
        bool down = KeyDown();
        bool pressed = down && !keyWasDown;
        keyWasDown = down;

        if (menu != null && Engine.Scene != paused) Forget();
        if (pressed)
        {
            if (menu != null) { if (menu.Focused) Close(); }
            else if (Engine.Scene is Level && TasBridge.Running)
            {
                if (StratJournalManager.Watching != null) StratJournalManager.StopWatching();
                else TasBridge.Stop();
                waiting = 0;
            }
            else if (Engine.Scene is Level level && level.CanPause) Open(level);
        }
        if (waiting < 0) return;
        if (Engine.Scene is not Level now || ++waiting > StopWait) waiting = -1;
        else if (!TasBridge.Running && now.CanPause) { waiting = -1; Open(now); }
    }

    static bool KeyDown()
    {
        if (StratJournalModule.Settings.QuickMenu is not ButtonBinding binding || Engine.Commands.Open) return false;
        var keyboard = Keyboard.GetState();
        if (!OtherModifierDown(keyboard, binding))
            foreach (var key in binding.Keys)
                if (keyboard.IsKeyDown(key)) return true;
        if (binding.Buttons.Count == 0) return false;
        var pad = GamePad.GetState((PlayerIndex)Input.Gamepad);
        foreach (var button in binding.Buttons)
            if (pad.IsButtonDown(button)) return true;
        return false;
    }

    // Ctrl+N (CelesteTAS's simplified graphics) isn't N: a held modifier the binding doesn't name
    // means another mod's hotkey
    static readonly Keys[] Modifiers = { Keys.LeftControl, Keys.RightControl, Keys.LeftAlt, Keys.RightAlt, Keys.LeftShift, Keys.RightShift };

    static bool OtherModifierDown(KeyboardState keyboard, ButtonBinding binding)
    {
        foreach (var modifier in Modifiers)
            if (keyboard.IsKeyDown(modifier) && !binding.Keys.Contains(modifier)) return true;
        return false;
    }

    static void Open(Level level)
    {
        menu = StratJournalMenus.JournalPage(level, close: Close, leaving: Close);
        paused = level;
        level.StartPauseEffects();
        level.Paused = true;
        level.Add(menu);
        level.OnEndOfFrame += () => level.Entities.UpdateLists();
    }
    /// Closes every journal menu and unpauses the level as the pause menu does.
    static void Close()
    {
        if (paused == null) return;
        foreach (var open in paused.Entities.OfType<TextMenu>().ToList()) open.RemoveSelf();
        if (paused.Paused)
        {
            paused.EndPauseEffects();
            paused.Paused = false;
            paused.unpauseTimer = 0.15f;
            Audio.Play(SFX.ui_game_unpause);
        }
        Forget();
    }

    static void Forget() => (menu, paused) = (null, null);
}
