using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Celeste.Mod.StratJournal;

public static class StratList
{
    public static string FetchedPath => Path.Combine(Everest.PathSettings, "StratJournal", "fetched");
    static string IndexPath => Path.Combine(Everest.PathSettings, "StratJournal", "journal-index.json");

    static StratJournalSettings Settings => StratJournalModule.Settings;
    static List<string> WorkingCopies => Settings.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
    public static bool AuthorMode => Settings.AuthorMode && WorkingCopies.Count > 0;

    public static List<JournalEntry> Entries { get; private set; } = new();

    public static void Reload()
    {
        var working = AuthorMode ? WorkingCopies : new List<string>();
        var folders = working.Append(FetchedPath).Select(f => (f, Path.GetFileName(Path.TrimEndingDirectorySeparator(f))));

        var cached = JournalCache.Load(IndexPath, out string cacheError);
        if (cacheError != null) Logger.Warn(StratJournalManager.Tag, $"Rebuilding {IndexPath}: {cacheError}");
        var entries = JournalCache.Refresh(folders, cached, out bool changed, out var problems);
        foreach (string problem in problems) Logger.Warn(StratJournalManager.Tag, $"Couldn't read {problem}");

        foreach (var entry in entries.Where(Chapters.Resolve))
        {
            LogMistakes(entry);
            changed = true;
        }
        if (changed) Save(entries);
        Entries = JournalSources.Shadow(entries, FetchedPath, working).Where(e => e.Listed && e.Watchable).ToList();
    }

    static void LogMistakes(JournalEntry entry)
    {
        if (entry.ReadError != null) Logger.Warn(StratJournalManager.Tag, $"{entry.Path}: {entry.ReadError}");
        if (!entry.Listed) return;
        foreach (string error in entry.Errors) Logger.Warn(StratJournalManager.Tag, $"{entry.Path} {error}");
        if (!entry.Watchable) Logger.Warn(StratJournalManager.Tag, $"{entry.Path} isn't in the journal: it needs a console load of an installed chapter");
    }

    static void Save(List<JournalEntry> entries)
    {
        try { JournalCache.Save(IndexPath, entries); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logger.Warn(StratJournalManager.Tag, $"Couldn't write {IndexPath}: {e.Message}"); }
    }
}
