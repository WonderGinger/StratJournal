using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// What a strat gets from the Frame Checker results beside it: the results, when they fit it, and
/// the durations, when they fit both. Problem says why something there doesn't fit, and Misfit is
/// the file that doesn't.
public readonly record struct FittingResults(FrameCheckerRun Run, FrameCheckerDurations Durations, string Problem, string Misfit = null)
{
    /// The problem as the game and Studio show it; why a file doesn't fit is for the log.
    public string Shown => Misfit == null ? Problem : Mistakes.ResultsDontFit(Misfit);
}

/// The Frame Checker results beside a strat (experiment.csv and experiment_durations.csv, from the
/// same experiment), and the one place that says whether they fit it. The files are read once
/// (Beside); For is asked again whenever the strat's lines change.
public sealed class StratResults
{
    public const string FileName = "experiment.csv";
    // no files' stamp, so they're read again next time
    const long Unread = -1;
    // the base game's chapters are named by their ID
    static readonly Regex BaseGame = new(@"^Celeste/(\d+)-");

    FrameCheckerRun run;
    FrameCheckerDurations durations;
    // wrong whatever the strat's lines are
    string problem, runProblem, durationsProblem;

    /// The strat's experiment.csv, whether or not it fits; null without one, or when its folder
    /// holds other strats too.
    public string Path { get; private set; }
    /// StampOf the files as they were read.
    public long Stamp { get; private set; }

    /// Reads the files beside a strat.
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
        // open in another program, say
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new StratResults { Stamp = Unread, problem = Mistakes.ResultsUnreadable(e.Message) };
        }
    }

    /// Reads the files' text; the durations may be null.
    public static StratResults Parse(string csv, string frames = null)
    {
        var results = new StratResults { run = FrameCheckerRun.Parse(csv, out string error) };
        results.runProblem = error;
        if (frames == null) return results;
        results.durations = FrameCheckerDurations.Parse(frames, out error);
        results.durationsProblem = error;
        return results;
    }

    /// The files' sizes and times folded together, and whether other strats are there, to notice a
    /// change; 0 without experiment.csv.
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

    // whether a folder holds more than one strat
    static bool Shared(string folder)
    {
        try { return Directory.EnumerateFiles(folder.Length == 0 ? "." : folder, "*.tas").Skip(1).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// What of them fits the strat with these lines: the chapter and side it loads, and its ranges.
    /// Its other inputs can't be told apart from the ones the experiment ran with.
    public FittingResults For(TasScan strat)
    {
        if (problem != null) return new(null, null, problem);
        if (run == null) return runProblem == null ? default : Misfit(null, FileName, runProblem);
        if ((Elsewhere(strat) ?? run.Mismatch(FrameCheckerRun.RangesIn(strat.Lines))) is { } wrong) return Misfit(null, FileName, wrong);
        if ((durationsProblem ?? durations?.Mismatch(strat.Lines, run)) is { } off) return Misfit(run, FrameCheckerDurations.FileName, off);
        return new(run, durations, null);
    }

    static FittingResults Misfit(FrameCheckerRun run, string file, string why) => new(run, null, $"{file} doesn't fit: {why}", file);

    // a file without a console load (one that others Read) could be for any chapter
    string Elsewhere(TasScan strat)
    {
        if (strat.LoadArea is not string area) return null;
        if (run.AreaSid.Length > 0 && !SameChapter(area, run.AreaSid)) return $"it's for {run.AreaSid}, the strat loads {area}";
        return run.AreaMode == strat.LoadSide ? null : $"it's for side {Side(run.AreaMode)}, the strat is on side {Side(strat.LoadSide)}";
    }

    static char Side(int side) => "ABC"[Math.Clamp(side, 0, 2)];

    // a console load names its chapter by its SID or its ID; other maps' IDs aren't known here
    static bool SameChapter(string area, string sid)
    {
        if (!int.TryParse(area, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return area.Equals(sid, StringComparison.OrdinalIgnoreCase);
        if (sid == "Celeste/LostLevels") return id == 10;
        return BaseGame.Match(sid) is { Success: true } chapter ? int.Parse(chapter.Groups[1].Value) == id : id > 10;
    }
}
