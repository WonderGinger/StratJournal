using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

public readonly record struct FittingResults(FrameCheckerRun Run, FrameCheckerDurations Durations, string Problem, string Misfit = null)
{
    public string Shown => Misfit == null ? Problem : Mistakes.ResultsDontFit(Misfit);
}

public sealed class StratResults
{
    public const string FileName = "experiment.csv";
    const long ReadAgain = -1;
    static readonly Regex BaseGame = new(@"^Celeste/(\d+)-");

    FrameCheckerRun run;
    FrameCheckerDurations durations;
    string problem, runProblem, durationsProblem;

    public string Path { get; private set; }
    public long Stamp { get; private set; }

    public static StratResults Beside(string strat)
    {
        long stamp = StampOf(strat);
        if (stamp == 0) return new StratResults();
        string folder = System.IO.Path.GetDirectoryName(strat) ?? "";
        string csv = System.IO.Path.Combine(folder, FileName), frames = System.IO.Path.Combine(folder, FrameCheckerDurations.FileName);
        try
        {
            if (Shared(folder)) return new StratResults { Stamp = stamp, problem = Mistakes.ResultsShared(FileName) };
            var results = Parse(File.ReadAllText(csv), File.Exists(frames) ? File.ReadAllText(frames) : null);
            (results.Path, results.Stamp) = (csv, stamp);
            return results;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new StratResults { Stamp = ReadAgain, problem = Mistakes.ResultsUnreadable(e.Message) };
        }
    }

    public static StratResults Parse(string csv, string frames = null)
    {
        var results = new StratResults { run = FrameCheckerRun.Parse(csv, out string error) };
        results.runProblem = error;
        if (frames == null) return results;
        results.durations = FrameCheckerDurations.Parse(frames, out error);
        results.durationsProblem = error;
        return results;
    }

    public static long StampOf(string strat)
    {
        string folder = System.IO.Path.GetDirectoryName(strat) ?? "";
        var csv = new FileInfo(System.IO.Path.Combine(folder, FileName));
        if (!csv.Exists) return 0;
        var frames = new FileInfo(System.IO.Path.Combine(folder, FrameCheckerDurations.FileName));
        long stamp = csv.LastWriteTimeUtc.Ticks ^ (csv.Length << 40);
        if (frames.Exists) stamp ^= (frames.LastWriteTimeUtc.Ticks << 1) ^ (frames.Length << 48);
        return Shared(folder) ? ~stamp : stamp;
    }

    static bool Shared(string folder)
    {
        try { return Directory.EnumerateFiles(folder.Length == 0 ? "." : folder, "*.tas").Skip(1).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public FittingResults For(TasScan strat)
    {
        if (problem != null) return new(null, null, problem);
        if (run == null) return runProblem == null ? default : Misfit(null, FileName, runProblem);
        if ((Elsewhere(strat) ?? run.Mismatch(FrameCheckerRun.RangesIn(strat.Lines))) is { } wrong) return Misfit(null, FileName, wrong);
        if ((durationsProblem ?? durations?.Mismatch(strat.Lines, run)) is { } off) return Misfit(run, FrameCheckerDurations.FileName, off);
        return new(run, durations, null);
    }

    static FittingResults Misfit(FrameCheckerRun run, string file, string why) => new(run, null, $"{file} doesn't fit: {why}", file);

    string Elsewhere(TasScan strat)
    {
        if (strat.LoadArea is not string area) return null;
        if (run.AreaSid.Length > 0 && !SameChapter(area, run.AreaSid)) return $"it's for {run.AreaSid}, the strat loads {area}";
        return run.AreaMode == strat.LoadSide ? null : $"it's for side {JournalEntry.SideLetter(run.AreaMode)}, the strat is on side {JournalEntry.SideLetter(strat.LoadSide)}";
    }

    // only the base game's IDs are known here
    static bool SameChapter(string area, string sid)
    {
        if (!int.TryParse(area, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return area.Equals(sid, StringComparison.OrdinalIgnoreCase);
        if (sid == "Celeste/LostLevels") return id == 10;
        return BaseGame.Match(sid) is { Success: true } chapter ? int.Parse(chapter.Groups[1].Value) == id : id > 10;
    }
}
