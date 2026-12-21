using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The journal's Mod Options entries (flat: switches, Open Journal, authors' folders, key bindings), the page they
/// and the quick menu's key open in a level, and each strat's page (Watch, Watch From, details).
public static class StratJournalMenus
{
    const int RoomsShown = 6;

    static StratJournalSettings Settings => StratJournalModule.Settings;

    public static void AddOptions(TextMenu options)
    {
        options.Add(new TextMenu.OnOff(Dialog.Clean(DialogIds.JournalAnnotationsId), Settings.Annotations)
            .Change(on => { Settings.Annotations = on; StratJournalModule.Instance.SaveSettings(); }));
        // on the main menu, the book; in a level, the strats near the player
        options.Add(Button(Dialog.Clean(DialogIds.OpenJournalId), () =>
        {
            if (options.Scene is Overworld overworld) OuiStratJournal.Open(overworld);
            else if (options.Scene is Level level) OpenOver(options, back =>
            {
                var page = JournalPage(level, close: null, leaving: null);
                page.OnESC = page.OnCancel = page.OnPause = () => { page.RemoveSelf(); back(); };
                level.Add(page);
            });
        }));
        AddFetch(options);
        AddFolderOptions(options);
        // the quick menu's key, in Everest's own binding screens
        options.Add(Button(Dialog.Clean("options_keyconfig"), () => OpenBindings(options, new KeyboardBindings())));
        options.Add(Button(Dialog.Clean("options_btnconfig"), () => OpenBindings(options, new ControllerBindings())));
    }

    // Fetch Strats, the day of the last fetch (or "Never fetched") under it while it's chosen (as Everest's item
    // descriptions, but its text changes after a fetch), and what a fetch did (or is doing)
    static void AddFetch(TextMenu options)
    {
        var fetch = Button(Dialog.Clean(DialogIds.FetchId), null);
        var last = new TextMenuExt.EaseInSubHeaderExt(StratFetch.LastFetch(), false, options) { TextColor = Color.Gray, HeightExtra = 0f };
        // a fetch already running or done (the one at launch, or the button's before)
        string shown = StratFetch.Busy ? Dialog.Clean(DialogIds.FetchingId) : StratFetch.Said;
        var status = new TextMenuExt.EaseInSubHeaderExt(shown ?? "", shown != null, options) { HeightExtra = 0f };
        fetch.Pressed(() =>
        {
            if (StratFetch.Busy) return;
            (status.Title, status.FadeVisible) = (Dialog.Clean(DialogIds.FetchingId), true);
            StratFetch.Start(said =>
            {
                (status.Title, last.Title) = (said, StratFetch.LastFetch());
            });
        });
        fetch.OnEnter += () => last.FadeVisible = true;
        fetch.OnLeave += () => last.FadeVisible = false;
        options.Add(fetch);
        options.Add(last);
        options.Add(status);
    }

    // for strat authors, before the key config: Author Mode once there's a working copy, each working copy (pressing
    // it removes it), and adding the folder whose path is on the clipboard; saved as they change
    static void AddFolderOptions(TextMenu options)
    {
        TextMenu.OnOff authorMode = null;
        var folders = new List<TextMenu.Item>();
        var add = Button(Dialog.Clean(DialogIds.AddFolderId), null);
        var status = new TextMenuExt.EaseInSubHeaderExt("", false, options) { HeightExtra = 0f };

        void Saved() { StratJournalModule.Instance.SaveSettings(); StratJournalManager.Reload(); }
        void ShowFolder(string folder)
        {
            TextMenu.Button remove = null;
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            remove = Button($"{Dialog.Clean(DialogIds.RemoveFolderId)}: {(name.Length > 0 ? name : folder)}", () =>
            {
                Settings.Folders.RemoveAll(f => JournalSources.SameFolder(f, folder));
                options.Remove(remove);
                folders.Remove(remove);
                if (folders.Count == 0 && authorMode != null) { options.Remove(authorMode); authorMode = null; }
                options.Selection = options.Items.IndexOf(add);
                Saved();
            });
            folders.Add(remove);
            options.Insert(options.Items.IndexOf(add), remove);
        }
        void ShowAuthorMode()
        {
            if (authorMode != null || folders.Count == 0) return;
            authorMode = (TextMenu.OnOff)new TextMenu.OnOff(Dialog.Clean(DialogIds.AuthorModeId), Settings.AuthorMode)
                .Change(on => { Settings.AuthorMode = on; Saved(); });
            options.Insert(options.Items.IndexOf(folders[0]), authorMode);
        }

        add.Pressed(() =>
        {
            string folder = JournalSources.PastedFolder(TextInput.GetClipboardText());
            string problem = folder == null || !Directory.Exists(folder) ? Dialog.Clean(DialogIds.NotAFolderId)
                : Settings.Folders.Exists(f => !string.IsNullOrWhiteSpace(f) && JournalSources.SameFolder(f, folder)) ? Dialog.Clean(DialogIds.FolderListedId)
                : null;
            status.Title = problem ?? "";
            status.FadeVisible = problem != null;
            if (problem != null) return;
            // a first working copy is for seeing: Author Mode on
            if (folders.Count == 0) Settings.AuthorMode = true;
            Settings.Folders.Add(folder);
            ShowFolder(folder);
            ShowAuthorMode();
            options.Selection = options.Items.IndexOf(add);
            Saved();
        });
        options.Add(add);
        add.AddDescription(options, Dialog.Clean(DialogIds.AddFolderHintId));
        options.Add(status);
        foreach (string folder in Settings.Folders.Where(f => !string.IsNullOrWhiteSpace(f))) ShowFolder(folder);
        ShowAuthorMode();
    }

    // the journal's binding screens: resetting copies the game's bindings (and SpeedrunTool's Save
    // State) into the playback controls again
    sealed class KeyboardBindings() : ModuleSettingsKeyboardConfigUI(StratJournalModule.Instance)
    {
        // under the quick menu's entry and Play From Here's
        public override void Reload(int index = -1)
        {
            base.Reload(index);
            NoteCombo(this);
        }

        public override void Reset()
        {
            base.Reset();
            StratJournalModule.Settings.RecopyPlaybackKeyboard();
            Reload(Selection);
        }
    }

    sealed class ControllerBindings() : ModuleSettingsButtonConfigUI(StratJournalModule.Instance)
    {
        // under the quick menu's entry and Play From Here's
        public override void Reload(int index = -1)
        {
            base.Reload(index);
            NoteCombo(this);
        }

        public override void Reset()
        {
            base.Reset();
            StratJournalModule.Settings.RecopyPlaybackController();
            Reload(Selection);
        }
    }

    static void NoteCombo(TextMenu config)
    {
        // the quick menu's key and Play From Here's (the first setting and the last)
        int quickMenu = config.Items.FindIndex(item => item is TextMenu.Setting), playFromHere = config.Items.FindLastIndex(item => item is TextMenu.Setting);
        if (playFromHere > quickMenu) config.Insert(playFromHere + 1, new TextMenu.SubHeader(Dialog.Clean(DialogIds.ComboId), false));
        if (quickMenu >= 0) config.Insert(quickMenu + 1, new TextMenu.SubHeader(Dialog.Clean(DialogIds.ComboId), false));
    }

    static void OpenBindings(TextMenu options, TextMenu config)
    {
        options.Focused = false;
        if (config is KeyboardConfigUI keys) keys.OnClose = () => options.Focused = true;
        else if (config is ButtonConfigUI buttons) buttons.OnClose = () => options.Focused = true;
        Engine.Scene.Add(config);
        Engine.Scene.OnEndOfFrame += () => Engine.Scene.Entities.UpdateLists();
    }

    /// Open Journal, which leaves the level for the book, then the strats nearest the player (this
    /// room, this checkpoint, the rest of the chapter side), with the first of them chosen. close is
    /// what Esc does (set by the caller when null); leaving is called once a strat starts playing.
    internal static TextMenu JournalPage(Level level, Action close, Action leaving)
    {
        StratJournalManager.Reload();
        var entries = StratJournalManager.Entries;
        var page = new TextMenu();
        if (close != null) page.OnESC = page.OnCancel = page.OnPause = close;
        page.Add(new TextMenu.Header(Dialog.Clean(DialogIds.JournalId)));

        // where the pause menu's Save & Quit is off, so is this
        var open = Button(Dialog.Clean(DialogIds.OpenJournalId), () =>
        {
            page.Focused = false;
            OuiStratJournal.OpenFrom(level);
        });
        open.Disabled = level.SaveQuitDisabled || level.Tracker.GetEntity<Player>()?.StateMachine.State == Player.StReflectionFall;
        page.Add(open);

        void Group(string heading, IEnumerable<JournalEntry> group)
        {
            page.Add(new TextMenu.SubHeader(heading, false));
            foreach (var entry in group)
                page.Add(EntryButton(entry, () => OpenOver(page, back => OpenStrat(level, entry, back, leaving))));
        }

        var session = level.Session;
        string checkpoint = StratJournalManager.CheckpointOf(session);
        var nearby = JournalSearch.Nearby(entries, session.Area.SID, (int)session.Area.Mode, session.Level, checkpoint);
        string chapter = StratJournalManager.ChapterSide(session);
        if (nearby.Room.Count > 0) Group($"{Dialog.Clean(DialogIds.JournalHereId)} ({session.Level})", nearby.Room);
        if (nearby.Checkpoint.Count > 0) Group($"{Dialog.Clean(DialogIds.ThisCheckpointId)} ({checkpoint})", nearby.Checkpoint);
        if (nearby.Chapter.Count > 0) Group(chapter, nearby.Chapter);
        if (nearby.Room.Count + nearby.Checkpoint.Count + nearby.Chapter.Count == 0)
            page.Add(new TextMenu.SubHeader($"No strats for {chapter}. Someone should get on that", false));

        int first = page.Items.FindIndex(i => i.Hoverable && !i.Disabled && i != open);
        page.Selection = first >= 0 ? first : page.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        return page;
    }

    static TextMenu.Button Button(string label, Action pressed) => (TextMenu.Button)new TextMenu.Button(label).Pressed(pressed);

    internal static TextMenu.Item EntryButton(JournalEntry entry, Action open) => Button(JournalRooms.Label(entry), open);

    /// Opens a menu over another (one of these pages or Mod Options), which stops taking input and
    /// is hidden until it's closed, then comes back as it was.
    internal static void OpenOver(TextMenu page, Action<Action> open)
    {
        var scene = page.Scene;
        page.Focused = false;
        page.Visible = false;
        open(() => { page.Visible = true; page.Focused = true; });
        scene.OnEndOfFrame += () => scene.Entities.UpdateLists();
    }

    // ---- a strat's page ----------------------------------------------------------------

    /// A strat's page: Watch, Watch From each section, and what the journal knows about it.
    internal static void OpenStrat(Scene scene, JournalEntry entry, Action back, Action leaving = null)
    {
        var menu = new TextMenu();
        menu.OnESC = menu.OnCancel = menu.OnPause = () => { menu.RemoveSelf(); back(); };
        menu.Add(new TextMenu.Header(JournalRooms.Label(entry)));
        foreach (string line in Details(entry)) menu.Add(new TextMenu.SubHeader(line, false));

        // a CelesteTAS this version can't play with: the reason in place of Watch
        if (!TasBridge.Works) menu.Add(new TextMenu.SubHeader(Dialog.Clean(DialogIds.TasUnsupportedId), false));
        else
        {
            menu.Add(Button(Dialog.Clean(DialogIds.JournalWatchId), () => { if (StratJournalManager.Watch(entry)) leaving?.Invoke(); }));
            foreach (var section in entry.Sections)
                menu.Add(Button($"{Dialog.Clean(DialogIds.JournalWatchFromId)} {section.Name}", () => { if (StratJournalManager.Watch(entry, section)) leaving?.Invoke(); }));
        }

        menu.Add(Button(Dialog.Clean(DialogIds.JournalBackId), () => { menu.RemoveSelf(); back(); }));
        menu.Selection = menu.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        scene.Add(menu);
    }

    /// What a strat is, for someone learning it: where, the checkpoint, category, credit, tags and
    /// note. How it's made (annotations, mistakes, suggestions) is for its author, not here.
    internal static IEnumerable<string> Details(JournalEntry entry)
    {
        string rooms = entry.Rooms.Count == 0 ? "" : ": " + string.Join(", ", entry.Rooms.Take(RoomsShown)) + (entry.Rooms.Count > RoomsShown ? ", ..." : "");
        yield return entry.ChapterSide + rooms;
        if (entry.Checkpoint.Length > 0) yield return "Checkpoint: " + entry.Checkpoint;
        if (entry.Category.Length > 0) yield return "Category: " + entry.Category;
        if (entry.Credits.Count > 0) yield return "By " + string.Join(", ", entry.Credits);
        if (entry.Date.Length > 0) yield return entry.Date;
        if (entry.Tags.Count > 0) yield return "Tags: " + string.Join(", ", entry.Tags);
        foreach (string line in entry.Note.Split('\n').Where(l => l.Length > 0)) yield return line;
    }
}
