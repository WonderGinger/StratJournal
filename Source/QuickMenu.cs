using System.Linq;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The quick menu: its key opens the strats near the player over the paused level, nearest first,
/// then Search. Pressed during a TAS, it stops the TAS first. Pressed again, it closes the menu.
public static class QuickMenu
{
    static TextMenu menu;
    static Level paused;

    static bool FrozenBySavestate => SpeedrunTool.SaveLoad.StateManager.Instance.State != SpeedrunTool.SaveLoad.State.None;

    /// Once per game update, from the manager's Engine.Update hook. Everything bound to
    /// it has to be held together, as with CelesteTAS's and SpeedrunTool's hotkeys.
    public static void Update()
    {
        bool pressed = RealInput.ComboPressed(StratJournalModule.Settings.QuickMenu);
        if (menu != null && Engine.Scene != paused) Forget();
        if (!pressed) return;
        if (menu is { Focused: true }) { Close(); return; }
        if (menu != null || FrozenBySavestate || Engine.Scene is not Level level) return;
        if (StratJournalManager.Watching != null) StratJournalManager.StopWatching();
        else TasBridge.Stop();
        if (level.CanPause) Open(level);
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
