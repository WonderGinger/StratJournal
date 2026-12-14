using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// The strats in the game's journal (on the overworld), for people learning them: contents pages,
/// then each chapter's strats (JournalBook). Up and down move a cursor; confirm on a chapter turns
/// to it, on a strat shows its details with Watch and Watch From. Watching closes the journal, then
/// plays the strat. Without strats the journal gets no pages.
public static class JournalPages
{
    internal const int RowsPerPage = 13;
    // as the game's own pages: titles, then the rest
    internal static readonly Color Ink = Color.Black * 0.7f;
    internal static readonly Color Text = Color.Black * 0.6f;
    internal static readonly Color Highlight = Calc.HexToColor("f2c94c") * 0.55f;

    public static void Load() => Everest.Events.Journal.OnEnter += OnEnter;
    public static void Unload() => Everest.Events.Journal.OnEnter -= OnEnter;

    static void OnEnter(OuiJournal journal, Oui from)
    {
        StratJournalManager.Reload();
        if (StratJournalManager.Entries.Count == 0) return;
        var book = JournalBook.Pages(StratJournalManager.Entries, StratJournalManager.ChapterOrder,
            StratJournalManager.CheckpointOrder, RowsPerPage, "Other");

        // the contents' rows, a page at a time; the chapters' pages come after them
        var rows = new List<Action<ListPage>>();
        int firstChapterPage = 0;
        foreach (var line in JournalBook.Contents(book))
        {
            rows.Add(page => page.AddRow(() => TurnTo(journal, firstChapterPage + line.FirstPage),
                new FitCell(line.Chapter, 0.6f, Text),
                new FitCell(line.Strats.ToString(), 0.6f, Text, 0.5f)));
        }
        int contentsPages = (rows.Count + RowsPerPage - 1) / RowsPerPage;
        firstChapterPage = journal.Pages.Count + contentsPages;

        string title = Dialog.Clean(DialogIds.JournalId);
        for (int part = 0; part < contentsPages; part++)
        {
            var page = new ListPage(journal, (part == 0 ? title : $"{title} ({part + 1})", 900f), (Dialog.Clean(DialogIds.StratsId), 200f));
            foreach (var add in rows.Skip(part * RowsPerPage).Take(RowsPerPage)) add(page);
            journal.Pages.Add(page);
        }
        foreach (var page in book) journal.Pages.Add(new StratsPage(journal, page));
    }

    // a flip forward to a page further on
    static void TurnTo(OuiJournal journal, int target)
    {
        if (target <= journal.PageIndex || target >= journal.Pages.Count) return;
        Audio.Play(SFX.ui_world_journal_page_main_forward);
        journal.PageIndex = target - 1;
        journal.dotTarget = target - 1;
        journal.Add(new Coroutine(journal.TurnPage(1)));
    }

    /// Closes the journal as Back does, and plays the strat once it's gone.
    internal static void Watch(OuiJournal journal, JournalEntry entry, Section? from)
    {
        journal.PageTurningLocked = false;
        journal.Close();
        journal.Add(new Coroutine(WatchOnceClosed(journal, entry, from)));
    }

    static IEnumerator WatchOnceClosed(OuiJournal journal, JournalEntry entry, Section? from)
    {
        // the journal's Leave hides it last, after freeing its pages' textures
        while (journal.Visible) yield return null;
        StratJournalManager.Watch(entry, from);
    }
}

/// Text in a table column, made smaller to fit it.
sealed class FitCell : OuiJournalPage.Cell
{
    readonly string text;
    readonly float scale, justifyX, width;
    readonly Color color;

    public FitCell(string text, float scale, Color color, float justifyX = 0f, float width = 0f)
    {
        (this.text, this.scale, this.color, this.justifyX, this.width) = (text, scale, color, justifyX, width);
    }

    public override float Width() => width;

    public override void Render(Vector2 center, float columnWidth)
    {
        float measured = ActiveFont.Measure(text).X * scale;
        float fit = measured > columnWidth ? columnWidth / measured : 1f;
        ActiveFont.Draw(text, center + new Vector2(-columnWidth / 2f + columnWidth * justifyX, 0f), new Vector2(justifyX, 0.5f), Vector2.One * scale * fit, color);
    }
}

/// A journal page with a table and a cursor on its rows; confirm picks the row.
class ListPage : OuiJournalPage
{
    static readonly Vector2 TableAt = new(60f, 20f);
    readonly Table table = new();
    readonly List<Action> picks = new();
    float rowWidth;
    int index = -1;

    public ListPage(OuiJournal journal, params (string Text, float Width)[] columns) : base(journal)
    {
        PageTexture = "page";
        for (int i = 0; i < columns.Length; i++)
        {
            var (text, width) = columns[i];
            table.AddColumn(i == 0 ? new FitCell(text, 1f, JournalPages.Ink, 0f, width) : new FitCell(text, 0.6f, JournalPages.Ink, 0.5f, width));
            rowWidth += width + 20f;
        }
    }

    public void AddRow(Action pick, params Cell[] cells)
    {
        var row = table.AddRow();
        foreach (var cell in cells) row.Add(cell);
        picks.Add(pick);
        index = 0;
    }

    public override void Update()
    {
        if (index < 0) return;
        if (Input.MenuDown.Pressed) Move(1);
        else if (Input.MenuUp.Pressed) Move(-1);
        else if (Input.MenuConfirm.Pressed) picks[index]();
    }

    void Move(int by)
    {
        if (index + by < 0 || index + by >= picks.Count) return;
        index += by;
        Audio.Play(SFX.ui_world_journal_heart_roll);
        Redraw(Journal.CurrentPageBuffer);
    }

    public override void Redraw(VirtualRenderTarget buffer)
    {
        base.Redraw(buffer);
        Draw.SpriteBatch.Begin();
        DrawPage();
        Draw.SpriteBatch.End();
    }

    protected virtual void DrawPage()
    {
        if (index >= 0) Draw.Rect(TableAt.X, TableAt.Y + 130f + 60f * index - 27f, rowWidth, 54f, JournalPages.Highlight);
        table.Render(TableAt);
    }
}

/// A chapter's strats; confirm shows a strat's details on the page, with Watch and Watch From.
sealed class StratsPage : ListPage
{
    StratDetails details;

    public StratsPage(OuiJournal journal, BookPage page)
        : base(journal, (page.Title, 1000f), (Dialog.Clean(DialogIds.JournalCheckpointId), 470f))
    {
        foreach (var entry in page.Strats)
            AddRow(() => Open(entry),
                new FitCell(entry.Name, 0.6f, JournalPages.Text),
                new FitCell(Or(entry.EffectiveCheckpoint), 0.5f, JournalPages.Text, 0.5f));
    }

    static string Or(string value) => value.Length > 0 ? value : "-";

    void Open(JournalEntry entry)
    {
        Audio.Play(SFX.ui_world_journal_select);
        // the page has the cursor until Back: no turning, and cancel doesn't close the journal
        Journal.PageTurningLocked = true;
        details = new StratDetails(entry);
        Redraw(Journal.CurrentPageBuffer);
    }

    void Close()
    {
        Audio.Play(SFX.ui_main_button_back);
        Journal.PageTurningLocked = false;
        details = null;
        Redraw(Journal.CurrentPageBuffer);
    }

    public override void Update()
    {
        if (details == null) { base.Update(); return; }
        if (Input.MenuCancel.Pressed)
        {
            // taken here, so the journal doesn't also close on it once unlocked
            Input.MenuCancel.ConsumePress();
            Close();
        }
        else if ((Input.MenuDown.Pressed && details.Move(1)) || (Input.MenuUp.Pressed && details.Move(-1)))
        {
            Audio.Play(SFX.ui_world_journal_heart_roll);
            Redraw(Journal.CurrentPageBuffer);
        }
        else if (Input.MenuConfirm.Pressed)
        {
            if (details.Picked is StratDetails.Choice watch) JournalPages.Watch(Journal, details.Entry, watch.From);
            else Close();
        }
    }

    protected override void DrawPage()
    {
        if (details == null) base.DrawPage();
        else details.Render();
    }
}

/// A strat's details on its chapter's page: what it is on the left, Watch, Watch From each section
/// and Back on the right.
sealed class StratDetails
{
    public readonly record struct Choice(string Label, Section? From);

    const float Left = 70f, LeftWidth = 880f, Right = 1010f, RightWidth = 530f, Top = 160f;
    const float LineScale = 0.55f, LineHeight = 48f, ActionHeight = 60f;
    const int LinesShown = 17, ChoicesShown = 13;

    public JournalEntry Entry { get; }
    readonly List<string> lines = new();
    // Watch, Watch From each section, then Back (null)
    readonly List<Choice?> choices = new();
    int index, first;

    /// The chosen Watch, or null for Back.
    public Choice? Picked => choices[index];

    public StratDetails(JournalEntry entry)
    {
        Entry = entry;
        // long lines go on over more lines, at the details' size
        foreach (string detail in StratJournalMenus.Details(entry))
            lines.AddRange(ActiveFont.FontSize.AutoNewline(detail, (int)(LeftWidth / LineScale)).Split('\n'));
        if (lines.Count > LinesShown) lines[LinesShown - 1] = "...";

        choices.Add(new Choice(Dialog.Clean(DialogIds.JournalWatchId), null));
        foreach (var section in entry.Sections) choices.Add(new Choice($"{Dialog.Clean(DialogIds.JournalWatchFromId)} {section.Name}", section));
        choices.Add(null);
    }

    /// Moves the cursor; false at either end.
    public bool Move(int by)
    {
        int to = index + by;
        if (to < 0 || to >= choices.Count) return false;
        index = to;
        first = Math.Clamp(first, index - ChoicesShown + 1, index);
        return true;
    }

    public void Render()
    {
        Fit(Entry.Name, new Vector2(Left, 70f), 1f, 1470f, JournalPages.Ink);
        Draw.Rect(60f, 112f, 1490f, 4f, Color.Black * 0.3f);

        for (int i = 0; i < Math.Min(lines.Count, LinesShown); i++)
            Fit(lines[i], new Vector2(Left, Top + LineHeight * i), LineScale, LeftWidth, JournalPages.Text);

        for (int i = first; i < Math.Min(choices.Count, first + ChoicesShown); i++)
        {
            float y = Top + ActionHeight * (i - first);
            if (i == index) Draw.Rect(Right - 10f, y - 27f, RightWidth + 20f, 54f, JournalPages.Highlight);
            Fit(choices[i]?.Label ?? Dialog.Clean(DialogIds.JournalBackId), new Vector2(Right, y), 0.6f, RightWidth, JournalPages.Text);
        }
    }

    static void Fit(string text, Vector2 at, float scale, float width, Color color)
    {
        float measured = ActiveFont.Measure(text).X * scale;
        float fit = measured > width ? width / measured : 1f;
        ActiveFont.Draw(text, at, new Vector2(0f, 0.5f), Vector2.One * scale * fit, color);
    }
}
