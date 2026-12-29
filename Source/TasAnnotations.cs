using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Celeste.Mod.StratJournal;

public static class TasAnnotations
{
    // neither popup wraps
    const int StudioPopupWidth = 52, GamePopupWidth = 65, StudioPopupMistakes = 8;

    public static AnnotationTimeline Timeline { get; private set; } = AnnotationTimeline.Empty;

    static string shownMistakes;
    static (string Strat, StratResults Results) lastRead;
    static (string Path, long Stamp) boxesShown;

    static string FrameCheckerFolder => Path.Combine(Everest.PathGame, "FrameChecker");

    public static void Rebuild()
    {
        var parse = TasBridge.Parse();
        string file = TasBridge.FilePath;
        if (StratWatch.Playback is { } playback && JournalSources.SamePath(file, StratWatch.PlaybackPath))
        {
            file = playback.Strat;
            parse = playback.AsStrat(parse);
            StratWatch.FindVariations();
        }
        Timeline = AnnotationTimeline.Empty;
        var mistakes = new List<AnnotationError>();
        if (parse.Frames > 0)
        {
            var fits = new Dictionary<string, FittingResults>(StringComparer.OrdinalIgnoreCase);
            FittingResults Fit(string of) => fits.TryGetValue(of, out var fit) ? fit
                : fits[of] = parse.FileLines(of) is { } lines ? ResultsOf(of).For(TasScan.Read(of, string.Join("\n", lines))) : default;

            Timeline = AnnotationTimeline.Build(parse, of => Fit(of).Run);
            // the results there are the last experiment's, whatever file it was
            if (!JournalSources.SamePath(Path.GetDirectoryName(file) ?? "", FrameCheckerFolder))
            {
                ShowBoxes(ResultsOf(file));
                Fit(file);
            }
            foreach (var (of, fit) in fits.Where(f => f.Value.Problem != null))
            {
                Logger.Warn(StratJournalManager.Tag, $"{of}: {fit.Problem}");
                mistakes.Add(new AnnotationError(of, 0, fit.Shown));
            }
        }
        foreach (var error in Timeline.Errors) Logger.Warn(StratJournalManager.Tag, error.ToString());
        mistakes.AddRange(Timeline.Errors);
        Show(mistakes);
    }

    public static StratResults ResultsOf(string strat)
    {
        if (lastRead.Strat != strat || lastRead.Results.Stamp != StratResults.StampOf(strat)) lastRead = (strat, StratResults.Beside(strat));
        return lastRead.Results;
    }

    // the viewer may have hidden Frame Checker's overlay since the last watch
    public static void ShowBoxesAgain() => boxesShown = default;

    static void ShowBoxes(StratResults results)
    {
        if (results.Path is not string csv || FrameCheckerImports.ImportCSV == null || boxesShown == (csv, results.Stamp)) return;
        boxesShown = (csv, results.Stamp);
        bool worked = FrameCheckerImports.ImportCSV(Path.GetFullPath(csv));
        FrameCheckerImports.SetVisibility?.Invoke(worked);
        if (!worked) Logger.Warn(StratJournalManager.Tag, $"Frame Checker couldn't import {csv}");
    }

    static void Show(IReadOnlyList<AnnotationError> mistakes)
    {
        string text = string.Join("\n\n", mistakes.Take(StudioPopupMistakes).Select(e => e.InLines(StudioPopupWidth)));
        if (mistakes.Count > StudioPopupMistakes) text += "\n\n" + Mistakes.MoreInLog(mistakes.Count - StudioPopupMistakes);
        if (text == shownMistakes) return;
        shownMistakes = text;
        if (mistakes.Count == 0) return;
        TasApi.ShowStudioPopupMessage?.Invoke("StratJournal", Mistakes.StudioTitle(), text);
        string first = mistakes[0].ToString();
        if (first.Length > GamePopupWidth) first = first.Substring(0, GamePopupWidth) + "... (check log.txt)";
        StratJournalModule.PopupMessage(mistakes.Count == 1 ? Mistakes.One(first) : Mistakes.Several(mistakes.Count, first));
    }
}
