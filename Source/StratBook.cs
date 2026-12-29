using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace Celeste.Mod.StratJournal;

public partial class OuiStratJournal : Oui
{
    const float PageX = 128f, PageY = 120f, Fold = 805f;
    const float LeftX = 50f, RightX = 860f, PaneWidth = 700f;
    const float SearchY = 50f, SearchHeight = 60f, FilterY = 130f, FilterHeight = 40f;
    const float ListY = 310f, RowHeight = 46f, PageBottom = 960f;
    // above the rule printed across the game's page
    const float TitleY = SearchY + SearchHeight / 2f, PlaceY = 150f;
    const float StratsY = 200f, LabelHeight = 44f, WatchHeight = 50f, LineHeight = 38f, PreviewHeight = 400f;
    const int ListRows = (int)((PageBottom - ListY) / RowHeight);

    static readonly Color Ink = Color.Black * 0.7f, Body = Color.Black * 0.6f, Faint = Color.Black * 0.4f, Rule = Color.Black * 0.15f;
    static readonly Color Cursor = Calc.HexToColor("f2c94c") * 0.55f, Chosen = Calc.HexToColor("f2c94c") * 0.25f;

    enum Zone { Search, Filters, List, Right }
    enum RowKind { Chapter, Checkpoint, Room }

    sealed class Filter
    {
        public string Label;
        public List<string> Values;
        public Action<JournalQuery, string> Set;
        public int Index;
        public string Shown;
        public string Value => Index == 0 ? null : Values[Index - 1];
    }

    sealed record Row(RowKind Kind, string Text, string Count, RoomStrats Room, string Place);

    readonly JournalQuery query = new();
    readonly List<Filter> filters = new();
    List<JournalEntry> all = new();
    bool readAfterFetch;
    readonly List<Row> rows = new();
    Zone zone = Zone.List;
    int filter, row = -1, scroll;

    RoomStrats room;
    string roomPlace, roomTitle, stratTitle;
    List<string> labels = new();
    string authorModeLabel;
    readonly List<string> about = new();
    string watchLabel;
    int stratIndex, rightIndex;

    readonly StratPreview preview = new();

    string text = "";
    bool typing, commandsEnabled, mouseWasVisible, open;
    readonly Queue<char> typed = new();

    public OuiStratJournal()
    {
        Visible = false;
    }

    public static void Load() => Everest.Events.MainMenu.OnCreateButtons += AddButton;
    public static void Unload() => Everest.Events.MainMenu.OnCreateButtons -= AddButton;

    static void AddButton(OuiMainMenu menu, List<MenuButton> buttons)
    {
        int at = buttons.FindIndex(b => b is MainMenuSmallButton s && s.LabelName == "menu_modoptions");
        if (at < 0) at = buttons.FindIndex(b => b is MainMenuSmallButton s && s.LabelName == "menu_options");
        at = at < 0 ? buttons.Count - 1 : at + 1;
        buttons.Insert(at, new MainMenuSmallButton(DialogIds.JournalId, "menu/journal", menu, Vector2.Zero, Vector2.Zero, () =>
        {
            Audio.Play(SFX.ui_main_button_select);
            Open(menu.Overworld);
        }));
    }

    public static void Open(Overworld overworld)
    {
        Audio.Play(SFX.ui_world_journal_select);
        // a hot reload brings a new type the overworld doesn't know
        if (overworld.GetUI<OuiStratJournal>() == null) overworld.RegisterOui(typeof(OuiStratJournal));
        overworld.Goto<OuiStratJournal>();
    }

    static bool openOnMainMenu;

    sealed record Place(string Text, string Chapter, string Category, string Strat);
    static Place returnTo;

    public static void OpenFrom(Level level) => OpenFrom(level, null);

    static void OpenFrom(Level level, Place place)
    {
        (openOnMainMenu, returnTo) = (true, place);
        level.Paused = true;
#pragma warning disable CS0618
        Engine.TimeRate = 1f;
#pragma warning restore CS0618
        Audio.SetMusic(null);
        Audio.BusStopAll("bus:/gameplay_sfx", immediate: true);
        level.DoScreenWipe(false, () => Engine.Scene = new LevelExit(LevelExit.Mode.SaveAndQuit, level.Session, level.HiresSnow), hiresSnow: true);
        foreach (LevelEndingHook hook in level.Tracker.GetComponents<LevelEndingHook>())
            hook.OnEnd?.Invoke();
    }

    public override bool IsStart(Overworld overworld, Overworld.StartMode start)
    {
        if (openOnMainMenu && start == Overworld.StartMode.MainMenu)
        {
            openOnMainMenu = false;
            Add(new Coroutine(OpenOnMainMenu(overworld)));
        }
        return false;
    }

    static IEnumerator OpenOnMainMenu(Overworld overworld)
    {
        while (overworld.Current is OuiMainMenu { Focused: false }) yield return null;
        if (overworld.Current is OuiMainMenu) Open(overworld);
    }

    public override IEnumerator Enter(Oui from)
    {
        StratList.Reload();
        all = StratList.Entries;
        readAfterFetch = StratFetch.Busy;
        authorModeLabel = StratList.AuthorMode ? Dialog.Clean(DialogIds.AuthorModeId) : null;
        if (returnTo is { } place) (query.Text, query.Chapter, query.Category) = (text = place.Text, place.Chapter, place.Category);
        BuildFilters();
        Refresh();
        zone = row >= 0 ? Zone.List : Zone.Search;
        if (returnTo != null) Choose(returnTo.Strat);
        returnTo = null;

        open = true;
        mouseWasVisible = Engine.Instance.IsMouseVisible;
        Engine.Instance.IsMouseVisible = true;
        Overworld.ShowConfirmUI = false;
        Overworld.Mountain.AllowUserRotation = false;
        Visible = true;
        for (float p = 0f; p < 1f; p += Engine.DeltaTime / 0.4f)
        {
            X = -1920f + 1920f * Ease.CubeInOut(p);
            yield return null;
        }
        X = 0f;
    }

    public override IEnumerator Leave(Oui next)
    {
        Focused = false;
        Restore();
        for (float p = 0f; p < 1f; p += Engine.DeltaTime / 0.4f)
        {
            X = -1920f * Ease.CubeInOut(p);
            yield return null;
        }
        Visible = false;
    }

    // watching leaves the overworld without Leave
    public override void SceneEnd(Scene scene)
    {
        base.SceneEnd(scene);
        Restore();
    }

    void Restore()
    {
        if (!open) return;
        open = false;
        StopTyping();
        preview.Show(null);
        Engine.Instance.IsMouseVisible = mouseWasVisible;
        if (Overworld != null)
        {
            Overworld.ShowConfirmUI = true;
            Overworld.Mountain.AllowUserRotation = true;
        }
    }

    void Close()
    {
        Audio.Play(SFX.ui_world_journal_back);
        Overworld.Goto<OuiMainMenu>();
    }

    void BuildFilters()
    {
        filters.Clear();
        var chapters = JournalRooms.Group(all, Chapters.ChapterOrder, Chapters.CheckpointOrder).Select(c => c.Chapter).ToList();
        AddFilter(DialogIds.JournalChapterId, chapters, query.Chapter, (q, v) => q.Chapter = v);
        AddFilter(DialogIds.JournalCategoryId, JournalSearch.Values(all, JournalSearch.Categories), query.Category, (q, v) => q.Category = v);
    }

    void AddFilter(string dialogId, List<string> values, string before, Action<JournalQuery, string> set)
    {
        var f = new Filter { Label = Dialog.Clean(dialogId), Values = values, Set = set, Index = values.IndexOf(before) + 1 };
        set(query, f.Value);
        Show(f);
        filters.Add(f);
    }

    void Show(Filter f) => f.Shown = $"{f.Label}: {f.Value ?? Dialog.Clean(DialogIds.AnyId)}";

    void Turn(Filter f, int by)
    {
        if (f.Values.Count == 0) return;
        f.Index = (f.Index + by + f.Values.Count + 1) % (f.Values.Count + 1);
        f.Set(query, f.Value);
        Show(f);
        Audio.Play(by > 0 ? SFX.ui_main_button_toggle_on : SFX.ui_main_button_toggle_off);
        Refresh();
    }

    void Refresh()
    {
        var keep = row >= 0 ? rows[row].Room : null;
        rows.Clear();
        foreach (var chapter in JournalRooms.Group(JournalSearch.Find(all, query), Chapters.ChapterOrder, Chapters.CheckpointOrder))
        {
            rows.Add(new Row(RowKind.Chapter, chapter.Chapter, null, null, null));
            foreach (var checkpoint in chapter.Checkpoints)
            {
                if (checkpoint.Checkpoint.Length > 0) rows.Add(new Row(RowKind.Checkpoint, checkpoint.Checkpoint, null, null, null));
                string place = checkpoint.Checkpoint.Length > 0 ? $"{chapter.Chapter} · {checkpoint.Checkpoint}" : chapter.Chapter;
                foreach (var r in checkpoint.Rooms)
                {
                    string count = r.Strats.Count == 1 ? Dialog.Clean(DialogIds.OneStratId) : StratText.Words(DialogIds.StratCountId, r.Strats.Count);
                    rows.Add(new Row(RowKind.Room, r.Room, count, r, place));
                }
            }
        }
        row = keep == null ? -1 : rows.FindIndex(r => r.Room != null && SameRoom(r.Room, keep));
        if (row < 0) row = rows.FindIndex(r => r.Kind == RowKind.Room);
        scroll = Math.Clamp(scroll, 0, Math.Max(0, rows.Count - ListRows));
        ShowRow();
    }

    static bool SameRoom(RoomStrats a, RoomStrats b) =>
        a.Room == b.Room && a.Strats.Count > 0 && b.Strats.Count > 0 && a.Strats[0].ChapterSide == b.Strats[0].ChapterSide;

    void ShowRow()
    {
        var r = row >= 0 ? rows[row] : null;
        room = r?.Room;
        if (r != null)
        {
            EnsureVisible(row);
            (roomPlace, roomTitle) = (r.Place, r.Text);
            labels = JournalRooms.Labels(room.Strats, n => StratText.Words(DialogIds.UnnamedStratId, n));
            for (int i = 0; i < labels.Count; i++)
                if (room.Strats[i].Local) labels[i] += $" ({Dialog.Clean(DialogIds.LocalId)})";
        }
        else labels = new List<string>();
        rightIndex = 0;
        ShowStrat(0);
    }

    void Choose(string path)
    {
        int at = rows.FindIndex(r => r.Room != null && r.Room.Strats.Any(e => e.Path == path));
        if (at < 0) return;
        row = at;
        ShowRow();
        ShowStrat(room.Strats.FindIndex(e => e.Path == path));
        zone = Zone.Right;
        SetRight(LabelCount);
    }

    int LabelCount => room != null && room.Strats.Count > 1 ? room.Strats.Count : 0;
    int RightCount => LabelCount + (watchLabel != null ? 1 : 0);

    void ShowStrat(int index)
    {
        stratIndex = index;
        about.Clear();
        stratTitle = watchLabel = null;
        if (room == null) return;
        var e = room.Strats[index];
        preview.Show(Path.GetDirectoryName(e.Path));
        if (e.Named) stratTitle = e.Name;
        if (e.Local) about.Add(Dialog.Clean(DialogIds.LocalNoteId));
        foreach (string line in StratText.About(e))
            about.AddRange(ActiveFont.FontSize.AutoNewline(line, (int)(PaneWidth / 0.5f)).Split('\n'));
        if (!TasBridge.Works) { about.AddRange(ActiveFont.FontSize.AutoNewline(Dialog.Clean(DialogIds.TasUnsupportedId), (int)(PaneWidth / 0.5f)).Split('\n')); return; }
        watchLabel = Dialog.Clean(DialogIds.JournalWatchId);
    }
}
