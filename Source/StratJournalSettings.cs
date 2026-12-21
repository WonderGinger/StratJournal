using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StratJournal;

[SettingName(DialogIds.JournalId)]
public class StratJournalSettings : EverestModuleSettings
{
    /// An author's working copies (a clone of the strats repository, Frame Checker's
    /// Experiments), read but never written, while AuthorMode is on.
    [SettingIgnore]
    public List<string> Folders { get; set; } = new();

    /// The GitHub repository (owner/name) whose latest release Fetch Strats downloads; edited in
    /// the settings file, to try a fork's release.
    [SettingIgnore]
    public string Source { get; set; } = "WonderGinger/StratJournal-Strats";

    /// When a fetch last put a release in place; shown on the Fetch Strats button.
    [SettingIgnore]
    public DateTime? LastFetch { get; set; }

    /// Whether the working copies are read, standing in for published strats at the same paths;
    /// off shows what a player sees. Set in Mod Options, which shows it only with Folders.
    [SettingIgnore]
    public bool AuthorMode { get; set; } = true;

    /// Whether annotations are drawn while a TAS plays; set in the journal's menu.
    [SettingIgnore]
    public bool Annotations { get; set; } = true;

    // the bindings, in the journal's Keyboard and Controller Config: several keys on a hotkey are
    // held together, any key bound to a playback control works by itself

    /// Opens the quick menu in a level.
    [SettingSubHeader(DialogIds.HotkeysId)]
    [SettingName(DialogIds.QuickMenuKeyId)]
    [DefaultButtonBinding(buttons: [], keys: [Keys.N])]
    public ButtonBinding QuickMenu { get; set; }

    // a copy of SpeedrunTool's Save State at first, held together like it (SpeedrunTool's own
    // hotkeys are off while a TAS plays)
    [SettingName(DialogIds.PlayFromHereId)]
    public ButtonBinding PlaybackPlayFromHere { get; set; }

    // the playback bar's controls, while the journal plays a strat; they start as copies of the
    // game's own bindings (PlaybackBindings), as ClimbTrials' replay controls do
    [SettingSubHeader(DialogIds.PlaybackKeysId)]
    [SettingName(DialogIds.PlayPauseId)]
    public ButtonBinding PlaybackPlayPause { get; set; }

    [SettingName(DialogIds.StepForwardId)]
    public ButtonBinding PlaybackStepForward { get; set; }

    [SettingName(DialogIds.StepBackId)]
    public ButtonBinding PlaybackStepBack { get; set; }

    [SettingName(DialogIds.FasterId)]
    public ButtonBinding PlaybackFaster { get; set; }

    [SettingName(DialogIds.SlowerId)]
    public ButtonBinding PlaybackSlower { get; set; }

    [SettingName(DialogIds.RestartId)]
    public ButtonBinding PlaybackRestart { get; set; }

    [SettingName(DialogIds.StopId)]
    public ButtonBinding PlaybackStop { get; set; }

    // each playback control and the game binding it starts as a copy of
    IEnumerable<(Func<ButtonBinding> Get, Action<ButtonBinding> Set, Binding Game)> PlaybackBindings()
    {
        var game = Settings.Instance;
        yield return (() => PlaybackPlayPause, b => PlaybackPlayPause = b, game.Confirm);
        yield return (() => PlaybackStepForward, b => PlaybackStepForward = b, game.MenuRight);
        yield return (() => PlaybackStepBack, b => PlaybackStepBack = b, game.MenuLeft);
        yield return (() => PlaybackFaster, b => PlaybackFaster = b, game.MenuUp);
        yield return (() => PlaybackSlower, b => PlaybackSlower = b, game.MenuDown);
        yield return (() => PlaybackRestart, b => PlaybackRestart = b, game.Journal);
        yield return (() => PlaybackStop, b => PlaybackStop = b, game.Cancel);
    }

    /// Copies the game's bindings into the playback controls that have none yet (the first time).
    public void CopyMissingPlaybackBindings()
    {
        if (Settings.Instance == null) return;
        foreach (var (get, set, game) in PlaybackBindings())
        {
            if (get() != null) continue;
            var binding = new ButtonBinding();
            CopyKeyboard(binding, game);
            CopyController(binding, game);
            set(binding);
        }
        if (PlaybackPlayFromHere == null)
        {
            PlaybackPlayFromHere = new ButtonBinding();
            CopySaveStateKeyboard();
            CopySaveStateController();
        }
    }

    /// Copies the game's bindings again, as the config screens' reset does.
    public void RecopyPlaybackKeyboard()
    {
        foreach (var (get, _, game) in PlaybackBindings())
            if (get() is ButtonBinding binding) CopyKeyboard(binding, game);
        CopySaveStateKeyboard();
    }

    public void RecopyPlaybackController()
    {
        foreach (var (get, _, game) in PlaybackBindings())
            if (get() is ButtonBinding binding) CopyController(binding, game);
        CopySaveStateController();
    }

    void CopySaveStateKeyboard()
    {
        if (PlaybackPlayFromHere != null && SpeedrunTool.SpeedrunToolSettings.Instance?.KeyboardSaveState is { } keys)
            (PlaybackPlayFromHere.Keys, PlaybackPlayFromHere.MouseButtons) = (new List<Keys>(keys), new List<MInput.MouseData.MouseButtons>());
    }

    void CopySaveStateController()
    {
        if (PlaybackPlayFromHere != null && SpeedrunTool.SpeedrunToolSettings.Instance?.ControllerSaveState is { } buttons)
            PlaybackPlayFromHere.Buttons = new List<Buttons>(buttons);
    }

    static void CopyKeyboard(ButtonBinding binding, Binding game)
    {
        binding.Keys = new List<Keys>(game.Keyboard);
        binding.MouseButtons = new List<MInput.MouseData.MouseButtons>(game.Mouse);
    }

    static void CopyController(ButtonBinding binding, Binding game) => binding.Buttons = new List<Buttons>(game.Controller);
}
