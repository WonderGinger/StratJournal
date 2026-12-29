using System;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.StratJournal;

public static class StratText
{
    public static string Words(string id, params object[] with) => string.Format(Dialog.Get(id), with);

    public static IEnumerable<string> About(JournalEntry e)
    {
        var categories = JournalSearch.Categories(e).ToList();
        if (categories.Count > 0) yield return string.Join(", ", categories);
        if (e.Tags.Count > 0) yield return Words(DialogIds.TagsId, string.Join(", ", e.Tags));
        if (e.Credits.Count > 0) yield return Words(DialogIds.CreditId, string.Join(", ", e.Credits));
        if (e.Date.Length > 0) yield return e.Date;
        foreach (string line in e.Note.Split('\n').Where(l => l.Length > 0)) yield return line;
    }
}

/// Text for something drawn every frame, made again only when what it's about changes.
public sealed class CachedText<T>(Func<T, string> make)
{
    T about;
    string text;

    public string Of(T value)
    {
        if (text != null && EqualityComparer<T>.Default.Equals(about, value)) return text;
        about = value;
        return text = make(value);
    }
}
