using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

public static class StratJournalMenus
{
    const int RoomsShown = 6;

    static StratJournalSettings Settings => StratJournalModule.Settings;

    public static void AddOptions(TextMenu options)
    {
        options.Add(new TextMenu.OnOff(Dialog.Clean(DialogIds.JournalAnnotationsId), Settings.Annotations)
            .Change(on => { Settings.Annotations = on; StratJournalModule.Instance.SaveSettings(); }));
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
        options.Add(Button(Dialog.Clean("options_keyconfig"), () => OpenBindings(options, new KeyboardBindings())));
        options.Add(Button(Dialog.Clean("options_btnconfig"), () => OpenBindings(options, new ControllerBindings())));
    }

    static void AddFetch(TextMenu options)
    {
        var fetch = Button(Dialog.Clean(DialogIds.FetchId), null);
        var last = new TextMenuExt.EaseInSubHeaderExt(StratFetch.LastFetch(), false, options) { TextColor = Color.Gray, HeightExtra = 0f };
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

    static void AddFolderOptions(TextMenu options)
    {
        TextMenu.OnOff authorMode = null;
        var folders = new List<TextMenu.Item>();
        var add = Button(Dialog.Clean(DialogIds.AddFolderId), null);
        var status = new TextMenuExt.EaseInSubHeaderExt("", false, options) { HeightExtra = 0f };

        void Saved() { StratJournalModule.Instance.SaveSettings(); StratList.Reload(); }
        void ShowFolder(string folder)
        {
            TextMenu.Button remove = null;
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            remove = Button($"{Dialog.Clean(DialogIds.RemoveFolderId)}: {(name.Length > 0 ? name : folder)}", () =>
            {
                Settings.Folders.RemoveAll(f => JournalSources.SamePath(f, folder));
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
                : Settings.Folders.Exists(f => !string.IsNullOrWhiteSpace(f) && JournalSources.SamePath(f, folder)) ? Dialog.Clean(DialogIds.FolderListedId)
                : null;
            status.Title = problem ?? "";
            status.FadeVisible = problem != null;
            if (problem != null) return;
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

    sealed class KeyboardBindings() : ModuleSettingsKeyboardConfigUI(StratJournalModule.Instance)
    {
        public override void Reset()
        {
            base.Reset();
            StratJournalModule.Settings.RecopyPlaybackKeyboard();
            Reload(Selection);
        }
    }

    sealed class ControllerBindings() : ModuleSettingsButtonConfigUI(StratJournalModule.Instance)
    {
        public override void Reset()
        {
            base.Reset();
            StratJournalModule.Settings.RecopyPlaybackController();
            Reload(Selection);
        }
    }

    static void OpenBindings(TextMenu options, TextMenu config)
    {
        options.Focused = false;
        if (config is KeyboardConfigUI keys) keys.OnClose = () => options.Focused = true;
        else if (config is ButtonConfigUI buttons) buttons.OnClose = () => options.Focused = true;
        Engine.Scene.Add(config);
        Engine.Scene.OnEndOfFrame += () => Engine.Scene.Entities.UpdateLists();
    }

    internal static TextMenu JournalPage(Level level, Action close, Action leaving)
    {
        StratList.Reload();
        var entries = StratList.Entries;
        var page = new TextMenu();
        if (close != null) page.OnESC = page.OnCancel = page.OnPause = close;
        page.Add(new TextMenu.Header(Dialog.Clean(DialogIds.JournalId)));

        var open = Button(Dialog.Clean(DialogIds.OpenJournalId), () =>
        {
            page.Focused = false;
            OuiStratJournal.OpenFrom(level);
        });
        page.Add(open);

        void Group(string heading, IEnumerable<JournalEntry> group)
        {
            page.Add(new TextMenu.SubHeader(heading, false));
            foreach (var entry in group)
                page.Add(EntryButton(entry, () => OpenOver(page, back => OpenStrat(level, entry, back, leaving))));
        }

        var session = level.Session;
        string checkpoint = Chapters.CheckpointOf(session);
        var nearby = JournalSearch.Nearby(entries, session.Area.SID, (int)session.Area.Mode, session.Level, checkpoint);
        string chapter = Chapters.ChapterSide(session);
        if (nearby.Room.Count > 0) Group($"{Dialog.Clean(DialogIds.JournalHereId)} ({session.Level})", nearby.Room);
        if (nearby.Checkpoint.Count > 0) Group($"{Dialog.Clean(DialogIds.ThisCheckpointId)} ({checkpoint})", nearby.Checkpoint);
        if (nearby.Chapter.Count > 0) Group(chapter, nearby.Chapter);
        if (nearby.Room.Count + nearby.Checkpoint.Count + nearby.Chapter.Count == 0)
            page.Add(new TextMenu.SubHeader(StratText.Words(DialogIds.NoStratsHereId, chapter), false));

        int first = page.Items.FindIndex(i => i.Hoverable && !i.Disabled && i != open);
        page.Selection = first >= 0 ? first : page.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        return page;
    }

    static TextMenu.Button Button(string label, Action pressed) => (TextMenu.Button)new TextMenu.Button(label).Pressed(pressed);

    internal static TextMenu.Item EntryButton(JournalEntry entry, Action open) => Button(JournalRooms.Label(entry), open);

    internal static void OpenOver(TextMenu page, Action<Action> open)
    {
        var scene = page.Scene;
        page.Focused = false;
        page.Visible = false;
        open(() => { page.Visible = true; page.Focused = true; });
        scene.OnEndOfFrame += () => scene.Entities.UpdateLists();
    }

    internal static void OpenStrat(Scene scene, JournalEntry entry, Action back, Action leaving = null)
    {
        var menu = new TextMenu();
        menu.OnESC = menu.OnCancel = menu.OnPause = () => { menu.RemoveSelf(); back(); };
        menu.Add(new TextMenu.Header(JournalRooms.Label(entry)));
        foreach (string line in Details(entry)) menu.Add(new TextMenu.SubHeader(line, false));

        if (!TasBridge.Works) menu.Add(new TextMenu.SubHeader(Dialog.Clean(DialogIds.TasUnsupportedId), false));
        else menu.Add(Button(Dialog.Clean(DialogIds.JournalWatchId), () => { if (StratWatch.Watch(entry)) leaving?.Invoke(); }));

        menu.Add(Button(Dialog.Clean(DialogIds.JournalBackId), () => { menu.RemoveSelf(); back(); }));
        menu.Selection = menu.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        scene.Add(menu);
    }

    internal static IEnumerable<string> Details(JournalEntry entry)
    {
        string rooms = entry.Rooms.Count == 0 ? "" : ": " + string.Join(", ", entry.Rooms.Take(RoomsShown)) + (entry.Rooms.Count > RoomsShown ? ", ..." : "");
        yield return entry.ChapterSide + rooms;
        if (entry.Checkpoint.Length > 0) yield return StratText.Words(DialogIds.CheckpointId, entry.Checkpoint);
        foreach (string line in StratText.About(entry)) yield return line;
    }
}
