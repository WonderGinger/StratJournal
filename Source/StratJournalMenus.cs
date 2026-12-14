using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The journal's Mod Options entries (flat: switches, Open Journal, key bindings), the journal page
/// they and the quick menu's key open, Search, and each strat's page (Watch, Watch From, details).
public static class StratJournalMenus
{
    static readonly Color ErrorColor = Calc.HexToColor("ff7070");
    const int ErrorsShown = 5, RoomsShown = 6, ResultsShown = 60;

    // the search's filters stay set between visits; its text starts empty each time
    static readonly JournalQuery query = new();

    static StratJournalSettings Settings => StratJournalModule.Settings;

    public static void AddOptions(TextMenu options)
    {
        options.Add(new TextMenu.OnOff(Dialog.Clean(DialogIds.JournalAnnotationsId), Settings.Annotations)
            .Change(on => { Settings.Annotations = on; StratJournalModule.Instance.SaveSettings(); }));
        options.Add(new TextMenu.OnOff(Dialog.Clean(DialogIds.JournalLoopId), Settings.Loop)
            .Change(on => { Settings.Loop = on; StratJournalModule.Instance.SaveSettings(); }));
        options.Add(Button(Dialog.Clean(DialogIds.OpenJournalId), () => OpenOver(options, back =>
        {
            var page = JournalPage(options.Scene, close: null, leaving: null);
            page.OnESC = page.OnCancel = page.OnPause = () => { page.RemoveSelf(); back(); };
            options.Scene.Add(page);
        })));
        // the quick menu's key, in Everest's own binding screens
        options.Add(Button(Dialog.Clean("options_keyconfig"), () => OpenBindings(options, new ModuleSettingsKeyboardConfigUI(StratJournalModule.Instance))));
        options.Add(Button(Dialog.Clean("options_btnconfig"), () => OpenBindings(options, new ModuleSettingsButtonConfigUI(StratJournalModule.Instance))));
    }

    static void OpenBindings(TextMenu options, TextMenu config)
    {
        options.Focused = false;
        if (config is KeyboardConfigUI keys) keys.OnClose = () => options.Focused = true;
        else if (config is ButtonConfigUI buttons) buttons.OnClose = () => options.Focused = true;
        Engine.Scene.Add(config);
        Engine.Scene.OnEndOfFrame += () => Engine.Scene.Entities.UpdateLists();
    }

    /// The journal: in a level, the strats nearest the player (this room, this checkpoint, the rest
    /// of the chapter side); elsewhere, every strat by folder. Then Search and the folder. close
    /// is what Esc does (set by the caller when null); leaving is called once a strat starts playing.
    internal static TextMenu JournalPage(Scene scene, Action close, Action leaving)
    {
        StratJournalManager.Reload();
        var entries = StratJournalManager.Entries;
        var page = new TextMenu();
        if (close != null) page.OnESC = page.OnCancel = page.OnPause = close;
        page.Add(new TextMenu.Header(Dialog.Clean(DialogIds.JournalId)));
        if (entries.Count > 0) page.Add(Button(Dialog.Clean(DialogIds.JournalSearchId), () => OpenOver(page, back => OpenSearch(scene, back, leaving))));

        void Group(string heading, IEnumerable<JournalEntry> group)
        {
            if (heading != null) page.Add(new TextMenu.SubHeader(heading, false));
            foreach (var entry in group)
                page.Add(EntryButton(entry, () => OpenOver(page, back => OpenStrat(scene, entry, back, leaving))));
        }

        if (scene is Level level)
        {
            var session = level.Session;
            string checkpoint = StratJournalManager.CheckpointOf(session);
            var nearby = JournalSearch.Nearby(entries, session.Area.SID, (int)session.Area.Mode, session.Level, checkpoint);
            string chapter = StratJournalManager.ChapterSide(session);
            if (nearby.Room.Count > 0) Group($"{Dialog.Clean(DialogIds.JournalHereId)} ({session.Level})", nearby.Room);
            if (nearby.Checkpoint.Count > 0) Group($"{Dialog.Clean(DialogIds.ThisCheckpointId)} ({checkpoint})", nearby.Checkpoint);
            if (nearby.Chapter.Count > 0) Group(chapter, nearby.Chapter);
            if (nearby.Room.Count + nearby.Checkpoint.Count + nearby.Chapter.Count == 0)
                page.Add(new TextMenu.SubHeader($"No strats for {chapter}", false));
        }
        else
        {
            // the journal folder's own strats first, without a heading; each extra folder under its name
            foreach (var folder in entries.GroupBy(e => e.Folder))
                Group(folder.Key.Length > 0 ? folder.Key : null, folder);
            if (entries.Count == 0) page.Add(new TextMenu.SubHeader("No strats: a .tas is listed once it has a #@ Strat line", false));
        }

        page.Add(new TextMenu.SubHeader("", false));
        page.Add(Button(Dialog.Clean(DialogIds.JournalOpenFolderId), StratJournalManager.OpenFolder));
        page.Selection = page.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        return page;
    }

    static TextMenu.Button Button(string label, Action pressed) => (TextMenu.Button)new TextMenu.Button(label).Pressed(pressed);

    internal static TextMenu.Item EntryButton(JournalEntry entry, Action open)
    {
        if (entry.ReadError != null) return new TextMenu.Button($"{entry.Name}: {entry.ReadError}") { Disabled = true };
        string errors = entry.Errors.Count switch { 0 => "", 1 => " (1 mistake)", int n => $" ({n} mistakes)" };
        return Button(entry.Name + errors, open);
    }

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

    // ---- search ----------------------------------------------------------------------

    /// Text to type plus a filter per field, with the matching strats below, updated as they change.
    /// leaving: called once a strat starts playing from here (the quick menu closes then).
    internal static void OpenSearch(Scene scene, Action back, Action leaving = null)
    {
        var entries = StratJournalManager.Entries;
        query.Text = "";
        var menu = new TextMenu();
        menu.OnESC = menu.OnCancel = menu.OnPause = () => { menu.RemoveSelf(); back(); };
        menu.Add(new TextMenu.Header(Dialog.Clean(DialogIds.JournalSearchId)));

        var text = new TextMenuExt.TextBox { PlaceholderText = "Names, notes, tags, rooms..." };
        menu.Add(text);

        var count = new TextMenu.SubHeader("", false);
        var results = new List<TextMenu.Item>();
        void Refresh()
        {
            foreach (var item in results) menu.Remove(item);
            results.Clear();
            var found = JournalSearch.Find(entries, query);
            count.Title = found.Count switch { 0 => "No strats match", 1 => "1 strat", int n => $"{n} strats" }
                + (found.Count > ResultsShown ? $", the first {ResultsShown} shown" : "");
            int at = menu.IndexOf(count) + 1;
            foreach (var entry in found.Take(ResultsShown))
            {
                var item = EntryButton(entry, () => OpenOver(menu, reopen => OpenStrat(scene, entry, reopen, leaving)));
                menu.Insert(at++, item);
                results.Add(item);
            }
            menu.RecalculateSize();
        }
        text.OnTextChange += typed => { query.Text = typed; Refresh(); };

        // the choices are the values the strats have; a kept filter whose value is gone becomes Any
        var chapters = JournalSearch.Values(entries, e => new[] { e.ChapterSide });
        var checkpoints = JournalSearch.Values(entries, e => new[] { e.EffectiveCheckpoint });
        var categories = JournalSearch.Values(entries, JournalSearch.Categories);
        var tags = JournalSearch.Values(entries, e => e.Tags);
        var credits = JournalSearch.Values(entries, e => new[] { e.EffectiveCredit });
        query.Chapter = Kept(query.Chapter, chapters);
        query.Checkpoint = Kept(query.Checkpoint, checkpoints);
        query.Room = Kept(query.Room, Rooms(entries, query.Chapter));
        query.Category = Kept(query.Category, categories);
        query.Tag = Kept(query.Tag, tags);
        query.Credit = Kept(query.Credit, credits);

        TextMenu.Option<string> rooms = null;
        menu.Add(Filter(DialogIds.JournalChapterId, chapters, query.Chapter, v =>
        {
            query.Chapter = v;
            query.Room = null;
            Fill(rooms, Rooms(entries, v), null);
            Refresh();
        }));
        menu.Add(Filter(DialogIds.JournalCheckpointId, checkpoints, query.Checkpoint, v => { query.Checkpoint = v; Refresh(); }));
        menu.Add(rooms = Filter(DialogIds.JournalRoomId, Rooms(entries, query.Chapter), query.Room, v => { query.Room = v; Refresh(); }));
        menu.Add(Filter(DialogIds.JournalCategoryId, categories, query.Category, v => { query.Category = v; Refresh(); }));
        menu.Add(Filter(DialogIds.JournalTagId, tags, query.Tag, v => { query.Tag = v; Refresh(); }));
        menu.Add(Filter(DialogIds.JournalCreditId, credits, query.Credit, v => { query.Credit = v; Refresh(); }));
        var mistakes = new TextMenu.Option<bool?>(Dialog.Clean(DialogIds.JournalMistakesId));
        mistakes.Add("Any", null, query.Mistakes == null).Add("With mistakes", true, query.Mistakes == true).Add("Without", false, query.Mistakes == false);
        menu.Add(mistakes.Change(v => { query.Mistakes = v; Refresh(); }));

        menu.Add(count);
        menu.Add(Button(Dialog.Clean(DialogIds.JournalBackId), () => { menu.RemoveSelf(); back(); }));
        Refresh();
        menu.Selection = menu.IndexOf(text);
        scene.Add(menu);
    }

    static TextMenu.Option<string> Filter(string dialogId, List<string> values, string current, Action<string> changed)
    {
        var option = new TextMenu.Option<string>(Dialog.Clean(dialogId));
        Fill(option, values, current);
        return option.Change(changed);
    }

    static string Kept(string value, List<string> values) =>
        value != null && values.Contains(value, StringComparer.OrdinalIgnoreCase) ? value : null;

    static void Fill(TextMenu.Option<string> option, List<string> values, string current)
    {
        option.Values.Clear();
        option.Index = 0;
        option.Add("Any", null, true);
        foreach (string value in values) option.Add(value, value, string.Equals(value, current, StringComparison.OrdinalIgnoreCase));
    }

    // rooms only make sense within a chapter
    static List<string> Rooms(List<JournalEntry> entries, string chapter) =>
        chapter == null ? new List<string>() : JournalSearch.Values(entries.Where(e => e.ChapterSide == chapter), e => e.Rooms);

    // ---- a strat's page ----------------------------------------------------------------

    /// A strat's page: Watch, Watch From each section, and what the journal knows about it.
    internal static void OpenStrat(Scene scene, JournalEntry entry, Action back, Action leaving = null)
    {
        var menu = new TextMenu();
        menu.OnESC = menu.OnCancel = menu.OnPause = () => { menu.RemoveSelf(); back(); };
        menu.Add(new TextMenu.Header(entry.Name));
        foreach (string line in Details(entry)) menu.Add(new TextMenu.SubHeader(line, false));

        if (entry.LoadsLevel)
        {
            menu.Add(Button(Dialog.Clean(DialogIds.JournalWatchId), () => { if (StratJournalManager.Watch(entry)) leaving?.Invoke(); }));
            foreach (var section in entry.Sections)
                menu.Add(Button($"{Dialog.Clean(DialogIds.JournalWatchFromId)} {section.Name}", () => { if (StratJournalManager.Watch(entry, section)) leaving?.Invoke(); }));
        }
        else menu.Add(new TextMenu.SubHeader("Watching needs a console load line", false));
        if (entry.ResultsProblem != null) menu.Add(new TextMenuExt.SubHeaderExt(entry.ResultsProblem) { TextColor = ErrorColor, HeightExtra = 0f });

        foreach (string error in entry.Errors.Take(ErrorsShown))
            menu.Add(new TextMenuExt.SubHeaderExt(error) { TextColor = ErrorColor, HeightExtra = 0f });
        if (entry.Errors.Count > ErrorsShown) menu.Add(new TextMenu.SubHeader($"...and {entry.Errors.Count - ErrorsShown} more in log.txt", false));

        menu.Add(Button(Dialog.Clean(DialogIds.JournalBackId), () => { menu.RemoveSelf(); back(); }));
        menu.Selection = menu.Items.FindIndex(i => i.Hoverable && !i.Disabled);
        scene.Add(menu);
    }

    static IEnumerable<string> Details(JournalEntry entry)
    {
        string rooms = entry.Rooms.Count == 0 ? "" : ": " + string.Join(", ", entry.Rooms.Take(RoomsShown)) + (entry.Rooms.Count > RoomsShown ? ", ..." : "");
        if (entry.ChapterSide != null) yield return entry.ChapterSide + rooms;
        else if (entry.Area != null) yield return $"Chapter {entry.Area} isn't installed";
        if (entry.Checkpoint.Length > 0) yield return "Checkpoint: " + entry.Checkpoint;
        else if (entry.CheckpointSuggestion != null) yield return $"Checkpoint: {entry.CheckpointSuggestion} (suggested from the {entry.CheckpointFrom})";
        if (entry.Category.Length > 0) yield return "Category: " + entry.Category;
        if (entry.Credit.Length > 0) yield return "By " + entry.Credit;
        else if (entry.CreditSuggestion != null) yield return $"By {entry.CreditSuggestion} (suggested from the file name)";
        if (entry.Tags.Count > 0) yield return "Tags: " + string.Join(", ", entry.Tags);
        foreach (string line in entry.Note.Split('\n').Where(l => l.Length > 0)) yield return line;
        var counts = new List<string>();
        if (entry.Annotations > 0) counts.Add(entry.Annotations == 1 ? "1 annotation" : $"{entry.Annotations} annotations");
        if (entry.FrameCheckerLines > 0) counts.Add($"{entry.FrameCheckerLines} Frame Checker lines");
        if (counts.Count > 0) yield return string.Join(", ", counts);
        if (entry.Results != null)
            yield return $"Frame Checker results: {entry.ResultsTrials} trials";
    }
}
