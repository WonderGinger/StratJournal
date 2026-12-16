using System;
using Celeste.Mod.SpeedrunTool.Message;

namespace Celeste.Mod.StratJournal;

public class StratJournalModule : EverestModule
{
    public static StratJournalModule Instance { get; private set; }

    public override Type SettingsType => typeof(StratJournalSettings);
    public static StratJournalSettings Settings => (StratJournalSettings)Instance._Settings;

    public StratJournalModule()
    {
        Instance = this;
#if DEBUG
        Logger.SetLogLevel(StratJournalManager.Tag, LogLevel.Verbose);
#else
        Logger.SetLogLevel(StratJournalManager.Tag, LogLevel.Info);
#endif
    }

    public override void Load()
    {
        StratJournalManager.Load();
        JournalPages.Load();
        OuiStratJournal.Load();
    }

    public override void Initialize() => StratJournalManager.Initialize();

    // before Everest makes the bindings' buttons: the playback controls start as copies of the game's
    public override void OnInputInitialize()
    {
        if (_Settings != null) Settings.CopyMissingPlaybackBindings();
        base.OnInputInitialize();
    }

    public override void Unload()
    {
        StratJournalManager.Unload();
        JournalPages.Unload();
        OuiStratJournal.Unload();
    }

    public override void CreateModMenuSection(TextMenu menu, bool inGame, FMOD.Studio.EventInstance snapshot)
    {
        // the settings are SettingIgnore and the key binding needs its own screens: the journal's entries
        CreateModMenuSectionHeader(menu, inGame, snapshot);
        StratJournalMenus.AddOptions(menu);
    }

    /// A message at the bottom left (SpeedrunTool's popup), and in log.txt.
    public static void PopupMessage(string message)
    {
        Logger.Info(StratJournalManager.Tag, message);
        // the popup reads the game's font, which throws until the language is loaded
        if (Dialog.Language != null) PopupMessageUtils.Show(message, null);
    }
}
