using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// Something wrong in a strats repository: the file (relative to it, with '/'), the line (from 1,
/// or 0 for the whole file) and what's wrong.
public readonly record struct Mistake(string File, int Line, string Message)
{
    public override string ToString() => $"{File}{(Line > 0 ? $" line {Line}" : "")}: {Message}";
    /// As GitHub Actions shows a mistake on the pull request's file.
    public string ForGitHub() => $"::error file={Escape(File).Replace(":", "%3A").Replace(",", "%2C")}{(Line > 0 ? $",line={Line}" : "")}::{Escape(Message)}";
    static string Escape(string text) => text.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");
}

/// Checks a strats repository before its strats are published. What the mod itself finds wrong with
/// a strat, and what it trusts the repository for: every strat is listed and alone in its folder,
/// and its chapter, checkpoint and rooms are the base game's.
public static class StratChecker
{
    /// The folder a release publishes; what's beside it (examples) is read, but may be drafts.
    public const string Published = "strats";

    static readonly Regex Name = new("^[a-z0-9._-]+$"), LineNumber = new(@"^line (\d+): ");

    public static List<Mistake> Check(string root, BaseGame game)
    {
        var mistakes = new List<Mistake>();
        string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        JournalFetch.MinVersion(root, out string manifest);
        if (manifest != null) mistakes.Add(new Mistake(JournalFetch.ManifestFile, 0, manifest));

        string published = Path.Combine(root, Published);
        if (!Directory.Exists(published)) mistakes.Add(new Mistake(Published, 0, "there's no folder of strats"));
        else
            foreach (string path in Directory.EnumerateFileSystemEntries(published, "*", SearchOption.AllDirectories))
                if (!Name.IsMatch(Path.GetFileName(path)))
                    mistakes.Add(new Mistake(Relative(path), 0, "names use lowercase letters, digits, - _ and . only"));

        foreach (var folder in JournalIndex.Files(root).GroupBy(f => f.Folder))
        {
            bool strats = folder.Key == Published || folder.Key.StartsWith(Published + "/");
            if (strats && folder.Count() > 1) mistakes.Add(new Mistake(folder.Key, 0, "more than one .tas: each strat has its own folder"));
            foreach (var (path, _) in folder)
            {
                var entry = JournalIndex.Read(path, folder.Key);
                foreach (string message in Problems(entry, strats, game))
                {
                    var line = LineNumber.Match(message);
                    mistakes.Add(new Mistake(Relative(path), line.Success ? int.Parse(line.Groups[1].Value) : 0, message.Substring(line.Length)));
                }
            }
        }
        return mistakes.OrderBy(m => m.File, StringComparer.Ordinal).ThenBy(m => m.Line).ToList();
    }

    static IEnumerable<string> Problems(JournalEntry entry, bool published, BaseGame game)
    {
        if (entry.ReadError != null) { yield return entry.ReadError; yield break; }
        foreach (string error in entry.Errors) yield return error;
        if (!entry.Listed)
        {
            if (published) yield return "no # @Strat line, so the journal doesn't list it";
            yield break;
        }
        if (entry.Area == null) { yield return "no console load line, so it can't be watched"; yield break; }
        if (game.Find(entry.Area) is not { } chapter) { yield return $"console load {entry.Area}: not one of the base game's chapters"; yield break; }
        if (entry.Side >= chapter.Sides.Count) { yield return $"{chapter.Sid} has no {JournalEntry.SideLetter(entry.Side)}-side"; yield break; }

        var side = chapter.Sides[entry.Side];
        if (entry.Checkpoint.Length > 0 && !side.Checkpoints.Contains(entry.Checkpoint))
            yield return $"no checkpoint \"{entry.Checkpoint}\" there: it's one of {string.Join(", ", side.Checkpoints)}";
        foreach (string room in new[] { entry.StratRoom, entry.Room }.Where(r => r != null).Distinct())
            if (!side.Rooms.Contains(room)) yield return $"no room \"{room}\" in {chapter.Sid} {JournalEntry.SideLetter(entry.Side)}";
    }
}
