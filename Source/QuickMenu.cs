using System.Linq;
using Monocle;

namespace Celeste.Mod.StratJournal;

public static class QuickMenu
{
    static TextMenu menu;
    static Level paused;

    static bool FrozenBySavestate => SpeedrunTool.SaveLoad.StateManager.Instance.State != SpeedrunTool.SaveLoad.State.None;

    public static void Update()
    {
        bool pressed = RealInput.ComboPressed(StratJournalModule.Settings.QuickMenu);
        if (menu != null && Engine.Scene != paused) Forget();
        if (!pressed) return;
        if (menu is { Focused: true }) { Close(); return; }
        if (menu != null || FrozenBySavestate || Engine.Scene is not Level level) return;
        if (StratWatch.Watching != null) StratWatch.StopWatching();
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
