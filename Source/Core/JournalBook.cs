using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

/// The strats as pages of the game's journal: a page per chapter side (more when it has more strats
/// than a page holds), in the game's chapter order, then the strats without an installed chapter.
/// A chapter's strats go in checkpoint order, then by name.
public static class JournalBook
{
    /// chapterOrder and checkpointOrder place a strat (int.MaxValue when unknown); other titles
    /// the strats without a chapter.
    public static List<BookPage> Pages(IEnumerable<JournalEntry> entries, Func<JournalEntry, int> chapterOrder,
        Func<JournalEntry, int> checkpointOrder, int perPage, string other)
    {
        var pages = new List<BookPage>();
        var chapters = entries
            .GroupBy(e => e.ChapterSide)
            .OrderBy(g => g.Key == null)
            .ThenBy(g => g.Key == null ? 0 : g.Min(chapterOrder))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var chapter in chapters)
        {
            var strats = chapter
                .OrderBy(checkpointOrder)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            string title = chapter.Key ?? other;
            for (int at = 0, part = 1; at < strats.Count; at += perPage, part++)
                pages.Add(new BookPage(part == 1 ? title : $"{title} ({part})", title, strats.Skip(at).Take(perPage).ToList()));
        }
        return pages;
    }

    /// One line per chapter for the contents: its first page (an index into pages) and its strats.
    public static List<ContentsLine> Contents(List<BookPage> pages)
    {
        var lines = new List<ContentsLine>();
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            if (lines.Count > 0 && lines[^1].Chapter == page.Chapter)
                lines[^1] = lines[^1] with { Strats = lines[^1].Strats + page.Strats.Count };
            else lines.Add(new ContentsLine(page.Chapter, i, page.Strats.Count));
        }
        return lines;
    }
}

/// A page of one chapter's strats; the chapter's later pages are titled "(2)", "(3)" and on.
public sealed record BookPage(string Title, string Chapter, List<JournalEntry> Strats);

public sealed record ContentsLine(string Chapter, int FirstPage, int Strats);
