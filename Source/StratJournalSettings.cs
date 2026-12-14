using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace Celeste.Mod.StratJournal;

[SettingName(DialogIds.JournalId)]
public class StratJournalSettings : EverestModuleSettings
{
    /// The journal folder; empty is Saves/StratJournal/journal.
    [SettingIgnore]
    public string Root { get; set; } = "";

    /// More journal folders, read but never written (Frame Checker's Experiments, a shared folder).
    [SettingIgnore]
    public List<string> Folders { get; set; } = new();

    /// Whether annotations are drawn while a TAS plays; set in the journal's menu.
    [SettingIgnore]
    public bool Annotations { get; set; } = true;

    /// Whether a watched strat plays again when it ends; set in the journal's menu.
    [SettingIgnore]
    public bool Loop { get; set; } = false;

    /// Opens the quick menu in a level; set in the journal's Keyboard and Controller Config.
    [SettingName(DialogIds.QuickMenuKeyId)]
    [DefaultButtonBinding(buttons: [], keys: [Keys.N])]
    public ButtonBinding QuickMenu { get; set; }
}
