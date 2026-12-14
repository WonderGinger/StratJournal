using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// Suggestions from a strat's file name, in the style of Frame Checker's experiments
/// ("7a 1500m yudrop - yujene"). They only fill what the file's own lines leave empty.
public static class FileNameHints
{
    static readonly Regex NotWord = new("[^a-z0-9]+");

    /// What follows the last " - ": the credit. Null without one.
    public static string Credit(string fileName)
    {
        int at = fileName.LastIndexOf(" - ", StringComparison.Ordinal);
        string credit = at > 0 ? fileName.Substring(at + 3).Trim() : "";
        return credit.Length > 0 ? credit : null;
    }

    /// The longest of the chapter's checkpoint names that the file name holds as whole words, or
    /// null. "1500 M" also matches "1500m".
    public static string Checkpoint(string fileName, IEnumerable<string> checkpoints)
    {
        var words = Words(fileName);
        string best = null;
        int bestLength = 0;
        foreach (string name in checkpoints)
        {
            var parts = Words(name);
            string joined = string.Concat(parts);
            if (parts.Count == 0 || joined.Length <= bestLength) continue;
            if (Contains(words, parts) || words.Contains(joined)) (best, bestLength) = (name, joined.Length);
        }
        return best;
    }

    static List<string> Words(string text) => NotWord.Split(text.ToLowerInvariant()).Where(w => w.Length > 0).ToList();

    static bool Contains(List<string> words, List<string> run)
    {
        for (int i = 0; i + run.Count <= words.Count; i++)
            if (words.Skip(i).Take(run.Count).SequenceEqual(run)) return true;
        return false;
    }
}
