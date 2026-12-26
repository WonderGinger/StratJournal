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

/// The Strat Journal as an open book, from the main menu. The left half has the search, the filters
/// and the matching rooms under their chapters and checkpoints; the right half has the room under
/// the cursor: its strats, the chosen one's preview (png or jpeg), what it is, and Watch. Mouse,
/// keyboard and controller move the same cursor: hover or the directions select, click or confirm
/// picks, cancel steps back.
public class OuiStratJournal : Oui
{
    // laid out on the game's journal page (1610 by 1000), from its top left
    const float PageX = 128f, PageY = 120f, Fold = 805f;
    const float LeftX = 50f, RightX = 860f, PaneWidth = 700f;
    const float SearchY = 50f, SearchHeight = 60f, FilterY = 130f, FilterHeight = 40f;
    const float ListY = 310f, RowHeight = 46f, PageBottom = 960f;
    // the page has a rule printed across it at 110-116: the room's title sits above it, with the search box
    const float TitleY = SearchY + SearchHeight / 2f, PlaceY = 150f;
    const float StratsY = 200f, LabelHeight = 44f, WatchHeight = 50f, LineHeight = 38f, PreviewHeight = 400f;
    // previews are decoded no bigger than this
    const int PreviewSize = 1280;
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
    // opened while a fetch ran: the list is read again once it's done
    bool fetchWaited;
    readonly List<Row> rows = new();
    Zone zone = Zone.List;
    int filter, row = -1, scroll;

    // the right half: the room, its strats, the chosen one's details and Watch
    RoomStrats room;
    string roomPlace, roomTitle, stratTitle;
    List<string> labels = new();
    // "Author Mode" while it's on, drawn on the left page; null otherwise
    string authorMode;
    readonly List<string> lines = new();
    // Watch's label, or null when the chosen strat can't be watched
    string watch;
    int strat, right;

    // the chosen strat's preview: read and decoded away from the game's thread, shown once it's ready
    string previewPath;
    Texture2D preview;
    Task<(string Path, int Width, int Height, byte[] Pixels)> previewLoad;

    // typing into the search
    string text = "";
    bool typing, commandsEnabled, mouseWasVisible, open;
    readonly Queue<char> typed = new();

    public OuiStratJournal()
    {
        Visible = false;
    }

    // ---- the main menu's button ----------------------------------------------------------

    public static void Load() => Everest.Events.MainMenu.OnCreateButtons += AddButton;
    public static void Unload() => Everest.Events.MainMenu.OnCreateButtons -= AddButton;

    // after Mod Options (else Options), as Everest places its own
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

    /// Opens the book from wherever the overworld is (the main menu, Mod Options).
    public static void Open(Overworld overworld)
    {
        Audio.Play(SFX.ui_world_journal_select);
        // a hot reload brings a new type the overworld hasn't registered
        if (overworld.GetUI<OuiStratJournal>() == null) overworld.RegisterOui(typeof(OuiStratJournal));
        overworld.Goto<OuiStratJournal>();
    }

    // ---- from a level ----------------------------------------------------------------------

    // set when a level is left for the book, until the overworld after it starts
    static bool openOnMainMenu;

    // what the book showed when a strat was watched from it
    sealed record Place(string Text, string Chapter, string Category, string Strat);
    // the place to open the book at, once
    static Place returnTo;

    /// Leaves the level as the pause menu's Save & Quit does (the session is saved, and it counts a
    /// death as that does), and opens the book on the overworld after it.
    public static void OpenFrom(Level level)
    {
        var session = level.Session;
        session.InArea = true;
        session.Deaths++;
        session.DeathsInCurrentLevel++;
        SaveData.Instance.AddDeath(session.Area);
        Leave(level);
    }

    /// Leaves the level a strat was watched in, and opens the book where it was. The level is paused
    /// from here on.
    static void ReturnFrom(Level level, Place place)
    {
        returnTo = place;
        level.Paused = true;
        Leave(level);
    }

    static void Leave(Level level)
    {
        openOnMainMenu = true;
        // as Save & Quit does, so a slowed moment (a cutscene's) doesn't carry over to the overworld
#pragma warning disable CS0618
        Engine.TimeRate = 1f;
#pragma warning restore CS0618
        Audio.SetMusic(null);
        Audio.BusStopAll("bus:/gameplay_sfx", immediate: true);
        level.DoScreenWipe(false, () => Engine.Scene = new LevelExit(LevelExit.Mode.SaveAndQuit, level.Session, level.HiresSnow), hiresSnow: true);
        foreach (LevelEndingHook hook in level.Tracker.GetComponents<LevelEndingHook>())
            hook.OnEnd?.Invoke();
    }

    // a Save & Quit starts the overworld on the main menu; after OpenFrom, the book opens from there
    // once it's ready, as its button would, so leaving the book goes back to the main menu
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

    // ---- entering and leaving --------------------------------------------------------------

    public override IEnumerator Enter(Oui from)
    {
        StratJournalManager.Reload();
        all = StratJournalManager.Entries;
        fetchWaited = StratFetch.Busy;
        authorMode = StratJournalManager.AuthorMode ? Dialog.Clean(DialogIds.AuthorModeId) : null;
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
        SetPreview(null);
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

    // ---- what's listed ---------------------------------------------------------------------

    void BuildFilters()
    {
        filters.Clear();
        var chapters = JournalRooms.Group(all, StratJournalManager.ChapterOrder, StratJournalManager.CheckpointOrder).Select(c => c.Chapter).ToList();
        AddFilter(DialogIds.JournalChapterId, chapters, query.Chapter, (q, v) => q.Chapter = v);
        AddFilter(DialogIds.JournalCategoryId, JournalSearch.Values(all, JournalSearch.Categories), query.Category, (q, v) => q.Category = v);
    }

    // the value set before stays while there's still a strat with it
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

    /// The rooms matching the search and filters; the cursor stays on its room when it still matches.
    void Refresh()
    {
        var keep = row >= 0 ? rows[row].Room : null;
        rows.Clear();
        foreach (var chapter in JournalRooms.Group(JournalSearch.Find(all, query), StratJournalManager.ChapterOrder, StratJournalManager.CheckpointOrder))
        {
            rows.Add(new Row(RowKind.Chapter, chapter.Chapter, null, null, null));
            foreach (var checkpoint in chapter.Checkpoints)
            {
                if (checkpoint.Checkpoint.Length > 0) rows.Add(new Row(RowKind.Checkpoint, checkpoint.Checkpoint, null, null, null));
                string place = checkpoint.Checkpoint.Length > 0 ? $"{chapter.Chapter} · {checkpoint.Checkpoint}" : chapter.Chapter;
                foreach (var r in checkpoint.Rooms)
                {
                    string count = r.Strats.Count == 1 ? "1 strat" : $"{r.Strats.Count} strats";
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

    // ---- the right half --------------------------------------------------------------------

    void ShowRow()
    {
        var r = row >= 0 ? rows[row] : null;
        room = r?.Room;
        if (r != null)
        {
            EnsureVisible(row);
            (roomPlace, roomTitle) = (r.Place, r.Text);
            labels = JournalRooms.Labels(room.Strats);
            for (int i = 0; i < labels.Count; i++)
                if (room.Strats[i].Local) labels[i] += $" ({Dialog.Clean(DialogIds.LocalId)})";
        }
        else labels = new List<string>();
        right = 0;
        ShowStrat(0);
    }

    // a strat by its path, with the cursor on its Watch, when it's listed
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
    int RightCount => LabelCount + (watch != null ? 1 : 0);

    void ShowStrat(int index)
    {
        strat = index;
        lines.Clear();
        stratTitle = watch = null;
        if (room == null) return;
        var e = room.Strats[index];
        SetPreview(PreviewFile(Path.GetDirectoryName(e.Path) ?? ""));
        if (e.Named) stratTitle = e.Name;
        if (e.Local) lines.Add(Dialog.Clean(DialogIds.LocalNoteId));
        foreach (string about in About(e))
            lines.AddRange(ActiveFont.FontSize.AutoNewline(about, (int)(PaneWidth / 0.5f)).Split('\n'));
        // a CelesteTAS this version can't play with: the reason in place of Watch
        if (!TasBridge.Works) { lines.AddRange(ActiveFont.FontSize.AutoNewline(Dialog.Clean(DialogIds.TasUnsupportedId), (int)(PaneWidth / 0.5f)).Split('\n')); return; }
        watch = Dialog.Clean(DialogIds.JournalWatchId);
    }

    /// What a strat is, for someone learning it.
    static IEnumerable<string> About(JournalEntry e)
    {
        var categories = JournalSearch.Categories(e).ToList();
        if (categories.Count > 0) yield return string.Join(", ", categories);
        if (e.Tags.Count > 0) yield return "Tags: " + string.Join(", ", e.Tags);
        if (e.Credits.Count > 0) yield return "By " + string.Join(", ", e.Credits);
        if (e.Date.Length > 0) yield return e.Date;
        foreach (string line in e.Note.Split('\n'))
            if (line.Length > 0) yield return line;
    }

    // the first of these beside a strat is its preview
    static readonly string[] PreviewNames = { "preview.png", "preview.jpg", "preview.jpeg" };

    static string PreviewFile(string folder)
    {
        foreach (string name in PreviewNames)
            if (File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name);
        return null;
    }

    void SetPreview(string path)
    {
        if (path == previewPath) return;
        previewPath = path;
        preview?.Dispose();
        preview = null;
        // FNA decodes PNG and JPEG alike
        previewLoad = path != null ? Task.Run(() => Decode(path)) : null;
    }

    static (string, int, int, byte[]) Decode(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Texture2D.TextureDataFromStreamEXT(stream, out int width, out int height, out byte[] pixels, PreviewSize, PreviewSize);
            return (path, width, height, pixels);
        }
        catch (Exception e)
        {
            Logger.Warn(StratJournalManager.Tag, $"Couldn't read {path}: {e.Message}");
            return (path, 0, 0, null);
        }
    }

    // a finished decode becomes the texture, unless another strat was chosen meanwhile
    void TakePreview()
    {
        if (previewLoad is not { IsCompleted: true }) return;
        var (path, width, height, pixels) = previewLoad.Result;
        previewLoad = null;
        if (path != previewPath || pixels == null) return;
        preview = new Texture2D(Engine.Graphics.GraphicsDevice, width, height);
        preview.SetData(pixels);
    }

    // ---- input -----------------------------------------------------------------------------

    public override void Update()
    {
        base.Update();
        TakePreview();
        if (fetchWaited && !StratFetch.Busy)
        {
            fetchWaited = false;
            all = StratJournalManager.Entries;
            BuildFilters();
            Refresh();
        }
        if (!Focused) return;
        UpdateMouse();
        if (typing) UpdateTyping();
        else UpdateKeys();
    }

    void UpdateKeys()
    {
        if (Input.MenuJournal.Pressed) { StartTyping(); return; }
        switch (zone)
        {
            case Zone.Search:
                if (Input.MenuConfirm.Pressed) StartTyping();
                else if (Input.MenuDown.Pressed) Focus(Zone.Filters, 0);
                else if (Back) { if (text.Length > 0) ClearSearch(); else Close(); }
                break;
            case Zone.Filters:
                if (Input.MenuUp.Pressed) Focus(filter > 0 ? Zone.Filters : Zone.Search, filter - 1);
                else if (Input.MenuDown.Pressed) { if (filter < filters.Count - 1) Focus(Zone.Filters, filter + 1); else if (row >= 0) Focus(Zone.List, 0); }
                else if (Input.MenuLeft.Pressed) Turn(filters[filter], -1);
                else if (Input.MenuRight.Pressed || Input.MenuConfirm.Pressed) Turn(filters[filter], 1);
                else if (Back) Close();
                break;
            case Zone.List:
                if (Input.MenuUp.Pressed) { if (!MoveRow(-1)) Focus(Zone.Filters, filters.Count - 1); }
                else if (Input.MenuDown.Pressed) MoveRow(1);
                else if ((Input.MenuRight.Pressed || Input.MenuConfirm.Pressed) && room != null) Focus(Zone.Right, 0);
                else if (Back) Close();
                break;
            case Zone.Right:
                if (Input.MenuUp.Pressed && right > 0) SetRight(right - 1);
                else if (Input.MenuDown.Pressed && right < RightCount - 1) SetRight(right + 1);
                else if (Input.MenuConfirm.Pressed) Pick();
                else if (Input.MenuLeft.Pressed || Back) Focus(Zone.List, 0);
                break;
        }
    }

    // cancel, or the Escape key
    static bool Back => Input.MenuCancel.Pressed || Input.ESC.Pressed;

    void Focus(Zone to, int index)
    {
        zone = to;
        if (to == Zone.Filters) filter = Math.Clamp(index, 0, filters.Count - 1);
        if (to == Zone.Right) SetRight(index);
        Audio.Play(SFX.ui_main_roll_up);
    }

    // the next room up or down; false at either end
    bool MoveRow(int by)
    {
        for (int i = row + by; i >= 0 && i < rows.Count; i += by)
        {
            if (rows[i].Kind != RowKind.Room) continue;
            SelectRow(i);
            return true;
        }
        return false;
    }

    void SelectRow(int i)
    {
        if (i == row) return;
        row = i;
        Audio.Play(SFX.ui_world_journal_heart_roll);
        ShowRow();
    }

    void EnsureVisible(int i)
    {
        // a room's headings come into view with it when they can
        int top = i;
        while (top > 0 && rows[top - 1].Kind != RowKind.Room && i - top < 2) top--;
        if (top < scroll) scroll = top;
        else if (i >= scroll + ListRows) scroll = i - ListRows + 1;
    }

    void SetRight(int index)
    {
        right = Math.Clamp(index, 0, Math.Max(0, RightCount - 1));
        if (right < LabelCount && right != strat) ShowStrat(right);
    }

    void Pick()
    {
        if (right < LabelCount)
        {
            ShowStrat(right);
            SetRight(LabelCount);
            Audio.Play(SFX.ui_main_button_select);
        }
        else if (watch != null && StratJournalManager.Watch(room.Strats[strat], Return()))
        {
            // the strat's console load leaves the overworld; SceneEnd tidies up
            Audio.Play(SFX.ui_main_button_select);
            Focused = false;
        }
    }

    // from the level the chosen strat plays in, back to this page
    Action<Level> Return()
    {
        var place = new Place(text, query.Chapter, query.Category, room.Strats[strat].Path);
        return level => ReturnFrom(level, place);
    }

    // ---- the mouse ---------------------------------------------------------------------------

    void UpdateMouse()
    {
        var mouse = MInput.Mouse;
        var at = mouse.Position - Position - new Vector2(PageX, PageY);
        if (mouse.WheelDelta != 0 && at.X < Fold)
            scroll = Math.Clamp(scroll - Math.Sign(mouse.WheelDelta) * 3, 0, Math.Max(0, rows.Count - ListRows));
        bool click = mouse.PressedLeftButton, back = mouse.PressedRightButton;
        if (!mouse.WasMoved && !click && !back) return;

        if (Inside(at, LeftX, SearchY, PaneWidth, SearchHeight))
        {
            if (click) StartTyping();
            return;
        }
        // while typing, only a click elsewhere takes the cursor away from the search
        if (typing)
        {
            if (!click) return;
            StopTyping();
        }

        for (int i = 0; i < filters.Count; i++)
        {
            if (!Inside(at, LeftX, FilterY + FilterHeight * i, PaneWidth, FilterHeight)) continue;
            (zone, filter) = (Zone.Filters, i);
            if (click || back) Turn(filters[i], click ? 1 : -1);
            return;
        }
        if (Inside(at, LeftX, ListY, PaneWidth, RowHeight * ListRows))
        {
            int i = scroll + (int)((at.Y - ListY) / RowHeight);
            if (i < rows.Count && rows[i].Kind == RowKind.Room)
            {
                zone = Zone.List;
                SelectRow(i);
                if (click) Focus(Zone.Right, 0);
            }
            return;
        }
        for (int i = 0; i < RightCount; i++)
        {
            if (!Inside(at, RightX, RightItemY(i) - RightItemHeight(i) / 2f, PaneWidth, RightItemHeight(i))) continue;
            if (zone != Zone.Right || right != i) { zone = Zone.Right; SetRight(i); }
            if (click) Pick();
            return;
        }
    }

    static bool Inside(Vector2 at, float x, float y, float width, float height) =>
        at.X >= x && at.X < x + width && at.Y >= y && at.Y < y + height;

    // the centre of a right-half item: the strats' labels from the top, Watch at the bottom
    float RightItemY(int i) => i < LabelCount
        ? StratsY + LabelHeight * (i + 0.5f)
        : PageBottom - WatchHeight * 0.5f;

    float RightItemHeight(int i) => i < LabelCount ? LabelHeight : WatchHeight;

    // ---- typing ----------------------------------------------------------------------------

    void StartTyping()
    {
        zone = Zone.Search;
        if (typing) return;
        typing = true;
        Audio.Play(SFX.ui_main_button_toggle_on);
        commandsEnabled = Engine.Commands.Enabled;
        Engine.Commands.Enabled = false;
        typed.Clear();
        TextInput.OnInput += OnTextInput;
    }

    void StopTyping()
    {
        if (!typing) return;
        typing = false;
        TextInput.OnInput -= OnTextInput;
        typed.Clear();
        MInput.Disabled = false;
        Engine.Commands.Enabled = commandsEnabled;
        Audio.Play(SFX.ui_main_button_toggle_off);
    }

    void OnTextInput(char c)
    {
        if (typing) typed.Enqueue(c);
    }

    // as Everest's text box: a key that typed something isn't also a menu button, even when the
    // character is refused (no room, not in the font); Enter types a control character, so it's Confirm
    void UpdateTyping()
    {
        bool consumed = false;
        while (typed.Count > 0)
        {
            char c = typed.Dequeue();
            if (c == '\b')
            {
                if (text.Length > 0) { text = text.Substring(0, text.Length - 1); Audio.Play(SFX.ui_main_rename_entry_backspace); Search(); }
                consumed = true;
            }
            else if (!char.IsControl(c))
            {
                if (ActiveFont.FontSize.Characters.ContainsKey(c) && ActiveFont.Measure(text + c).X * 0.6f < PaneWidth - 60f)
                {
                    text += c;
                    Audio.Play(SFX.ui_main_rename_entry_char);
                    Search();
                }
                else Audio.Play(SFX.ui_main_button_invalid);
                consumed = true;
            }
        }
        MInput.Disabled = consumed;
        if (consumed)
        {
            foreach (var input in MInput.VirtualInputs)
                if (input is VirtualButton button) button.ConsumePress();
            return;
        }
        if (Input.MenuConfirm.Pressed && row >= 0) { StopTyping(); Focus(Zone.List, 0); }
        else if (Input.MenuDown.Pressed) { StopTyping(); Focus(Zone.Filters, 0); }
        else if (Back && text.Length > 0) ClearSearch();
        else if (Back || Input.MenuConfirm.Pressed) StopTyping();
    }

    void Search()
    {
        query.Text = text;
        Refresh();
    }

    void ClearSearch()
    {
        text = "";
        Audio.Play(SFX.ui_main_rename_entry_backspace);
        Search();
    }

    // ---- drawing ---------------------------------------------------------------------------

    public override void Render()
    {
        var page = Position + new Vector2(PageX, PageY);
        var edge = MTN.Journal["edge"];
        edge.Draw(page - new Vector2(edge.Width, 0f));
        MTN.Journal["page"].Draw(page);
        Draw.Rect(page.X + Fold - 1f, page.Y + 40f, 2f, PageBottom - 40f, Rule);
        RenderLeft(page);
        RenderRight(page);
    }

    void RenderLeft(Vector2 page)
    {
        // the search box
        if (authorMode != null) Fit(authorMode, page + new Vector2(LeftX, SearchY / 2f), 0.45f, PaneWidth, Faint);
        var box = page + new Vector2(LeftX, SearchY);
        if (zone == Zone.Search) Draw.Rect(box.X, box.Y, PaneWidth, SearchHeight, typing ? Cursor : Chosen);
        Draw.HollowRect(box.X, box.Y, PaneWidth, SearchHeight, Faint);
        var textAt = box + new Vector2(20f, SearchHeight / 2f);
        if (text.Length > 0 || typing) ActiveFont.Draw(typing ? text + "_" : text, textAt, new Vector2(0f, 0.5f), Vector2.One * 0.6f, Ink);
        else Fit(Dialog.Clean(DialogIds.JournalSearchHintId), textAt, 0.6f, PaneWidth - 40f, Faint);

        for (int i = 0; i < filters.Count; i++)
        {
            var at = page + new Vector2(LeftX, FilterY + FilterHeight * i);
            if (zone == Zone.Filters && filter == i) Draw.Rect(at.X, at.Y, PaneWidth, FilterHeight, Cursor);
            Fit(filters[i].Shown, at + new Vector2(20f, FilterHeight / 2f), 0.5f, PaneWidth - 40f, filters[i].Index > 0 ? Ink : Body);
        }
        Draw.Rect(page.X + LeftX, page.Y + ListY - 20f, PaneWidth, 2f, Rule);

        if (rows.Count == 0)
        {
            string empty = all.Count > 0 ? "No strat results"
                : StratFetch.Busy ? Dialog.Clean(DialogIds.FetchingId) : "No strats: fetch using the Mod Options menu";
            ActiveFont.Draw(empty, page + new Vector2(LeftX + 20f, ListY + RowHeight / 2f), new Vector2(0f, 0.5f), Vector2.One * 0.55f, Faint);
            return;
        }
        for (int i = scroll; i < Math.Min(rows.Count, scroll + ListRows); i++)
        {
            var r = rows[i];
            var at = page + new Vector2(LeftX, ListY + RowHeight * (i - scroll) + RowHeight / 2f);
            switch (r.Kind)
            {
                case RowKind.Chapter:
                    Fit(r.Text, at + new Vector2(0f, 4f), 0.7f, PaneWidth, Ink);
                    break;
                case RowKind.Checkpoint:
                    Fit(r.Text, at + new Vector2(20f, 4f), 0.5f, PaneWidth - 20f, Faint);
                    break;
                default:
                    if (i == row) Draw.Rect(at.X, at.Y - RowHeight / 2f + 2f, PaneWidth, RowHeight - 4f, zone == Zone.List ? Cursor : Chosen);
                    Fit(r.Text, at + new Vector2(40f, 0f), 0.55f, PaneWidth - 200f, Body);
                    ActiveFont.Draw(r.Count, at + new Vector2(PaneWidth - 20f, 0f), new Vector2(1f, 0.5f), Vector2.One * 0.45f, Faint);
                    break;
            }
        }
        if (rows.Count > ListRows)
        {
            float height = RowHeight * ListRows;
            Draw.Rect(page.X + LeftX + PaneWidth + 12f, page.Y + ListY + height * scroll / rows.Count, 4f, height * ListRows / rows.Count, Faint);
        }
    }

    void RenderRight(Vector2 page)
    {
        if (room == null) return;
        Fit(roomTitle, page + new Vector2(RightX, TitleY), 0.8f, PaneWidth, Ink);
        Fit(roomPlace, page + new Vector2(RightX, PlaceY), 0.5f, PaneWidth, Faint);

        for (int i = 0; i < LabelCount; i++)
        {
            var at = page + new Vector2(RightX, RightItemY(i));
            if (zone == Zone.Right && right == i) Draw.Rect(at.X - 10f, at.Y - LabelHeight / 2f + 2f, PaneWidth + 20f, LabelHeight - 4f, Cursor);
            else if (strat == i) Draw.Rect(at.X - 10f, at.Y - LabelHeight / 2f + 2f, PaneWidth + 20f, LabelHeight - 4f, Chosen);
            Fit(labels[i], at + new Vector2(10f, 0f), 0.55f, PaneWidth - 20f, strat == i ? Ink : Body);
        }

        float y = StratsY + LabelHeight * LabelCount + (LabelCount > 0 ? 30f : 0f);
        if (preview != null)
        {
            // as big as fits the page's width and the preview's height
            float scale = Math.Min(PaneWidth / preview.Width, PreviewHeight / preview.Height);
            Draw.SpriteBatch.Draw(preview, page + new Vector2(RightX, y), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            y += preview.Height * scale + 20f;
        }
        if (stratTitle != null)
        {
            Fit(stratTitle, page + new Vector2(RightX, y + 20f), 0.75f, PaneWidth, Ink);
            y += 60f;
        }
        float bottom = PageBottom - (watch != null ? WatchHeight : 0f) - 20f;
        foreach (string line in lines)
        {
            if (y + LineHeight > bottom) break;
            Fit(line, page + new Vector2(RightX, y + LineHeight / 2f), 0.5f, PaneWidth, Body);
            y += LineHeight;
        }

        if (watch != null)
        {
            var at = page + new Vector2(RightX, RightItemY(LabelCount));
            if (zone == Zone.Right && right == LabelCount) Draw.Rect(at.X - 10f, at.Y - WatchHeight / 2f + 3f, PaneWidth + 20f, WatchHeight - 6f, Cursor);
            Fit(watch, at + new Vector2(10f, 0f), 0.6f, PaneWidth - 20f, Ink);
        }
    }

    /// Draws text left-justified, smaller when it's wider than width; returns the width drawn.
    static float Fit(string text, Vector2 at, float scale, float width, Color color)
    {
        float measured = ActiveFont.Measure(text).X * scale;
        if (measured > width) (scale, measured) = (scale * width / measured, width);
        ActiveFont.Draw(text, at, new Vector2(0f, 0.5f), Vector2.One * scale, color);
        return measured;
    }
}
