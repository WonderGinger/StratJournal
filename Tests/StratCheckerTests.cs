using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Celeste.Mod.StratJournal.Tests;

/// The strats repository's checker, on small repositories written to a temp folder.
public class StratCheckerTests
{
    const string Manifest = "{ \"minVersion\": \"0.1.0\" }";
    const string Good = "# @Strat\n# @Checkpoint, Old Trail\n# @Room, c-09\nconsole load 4 7900 -3360\n   1\n# @Text, hi\n  36";

    static List<Mistake> Check(params (string Path, string Text)[] files)
    {
        string root = Path.Combine(Path.GetTempPath(), "sj-checker-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var (path, text) in files)
            {
                string full = Path.Combine(root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
            return StratChecker.Check(root, BaseGame.Load());
        }
        finally { Directory.Delete(root, true); }
    }

    // the mistakes of one strat in an otherwise good repository
    static List<Mistake> CheckStrat(string text) => Check(("manifest.json", Manifest), ("strats/4a/some-strat/strat.tas", text));

    [Fact]
    public void AGoodRepositoryHasNoMistakes()
    {
        Assert.Empty(Check(("manifest.json", Manifest), ("README.md", "Anything"), ("strats/4a/old-trail/c-09_a/c-09_a.tas", Good),
            ("strats/4a/old-trail/c-09_a/preview.png", ""), ("strats/_shared/setup.tas", "   1"),
            // by SID and room, on another side
            ("strats/7b/b/b.tas", "# @Strat\n# @Checkpoint, 1500 M\nconsole hard Celeste/7-Summit c-01\n#lvl_c-01\n   1"),
            // beside the published strats: drafts and any names are fine, the mod's own checkout isn't read
            ("Examples/My Draft.tas", "   5,R"), (".strat-journal/x.tas", "# @Nonsense")));
    }

    [Theory]
    [InlineData("# @Strat\n", "", 0, "no # @Strat line")]
    [InlineData("Old Trail", "Old Trial", 0, "no checkpoint \"Old Trial\" there: it's one of Start, Shrine, Old Trail, Cliff Face")]
    [InlineData("# @Checkpoint, Old Trail\n", "", 1, "say which checkpoint")]
    [InlineData("c-09", "c-99", 0, "no room \"c-99\" in Celeste/4-GoldenRidge A")]
    [InlineData("# @Room, c-09\n", "", 1, "say which room")]
    [InlineData("console load 4 7900 -3360\n", "", 0, "no console load")]
    [InlineData("load 4", "load 44", 0, "console load 44: not one of the base game's chapters")]
    [InlineData("load 4", "rmx2 10", 0, "Celeste/LostLevels has no C-side")]
    [InlineData("load 4 7900 -3360", "load 4 c-0", 0, "no room \"c-0\"")]
    public void AStratsMistakesAreNamedByLine(string find, string replace, int line, string message)
    {
        Assert.Contains(find, Good);
        var mistake = Assert.Single(CheckStrat(Good.Replace(find, replace)));
        Assert.Equal(("strats/4a/some-strat/strat.tas", line), (mistake.File, mistake.Line));
        Assert.StartsWith(message, mistake.Message);
    }

    [Fact]
    public void AnAnnotationsMistakeIsNamedByLine()
    {
        var mistake = Assert.Single(CheckStrat(Good.Replace("# @Text, hi", "# @Txt, hi")));
        Assert.Equal((6, Mistakes.UnknownKind("Txt", string.Join(", ", AnnotationKinds.All.Select(k => k.Name)))), (mistake.Line, mistake.Message));
    }

    [Fact]
    public void TheRepositorysOwnMistakes()
    {
        Assert.Equal(new[] { "manifest.json: there's no manifest.json", "strats: there's no folder of strats" }, Check(("README.md", "")).Select(m => m.ToString()));
        Assert.Contains("minVersion", Assert.Single(Check(("manifest.json", "{}"), ("strats/a/a.tas", Good))).Message);

        var two = Check(("manifest.json", Manifest), ("strats/a/one.tas", Good), ("strats/a/two.tas", Good));
        Assert.Equal("strats/a: more than one .tas: each strat has its own folder", Assert.Single(two).ToString());

        var names = Check(("manifest.json", Manifest), ("strats/4A/my strat/strat.tas", Good), ("strats/4A/my strat/preview.png", ""));
        Assert.Equal(new[] { "strats/4A", "strats/4A/my strat" }, names.Select(m => m.File));

        // results of another strat
        var results = Check(("manifest.json", Manifest), ("strats/a/a.tas", Good), ("strats/a/experiment.csv", "nonsense"));
        Assert.Contains("experiment.csv doesn't fit", Assert.Single(results).Message);
    }

    [Fact]
    public void GitHubGetsMistakesOnTheirLines()
    {
        Assert.Equal("::error file=strats/a%2Cb.tas,line=3::50%25 wrong%0Aand more", new Mistake("strats/a,b.tas", 3, "50% wrong\nand more").ForGitHub());
        Assert.Equal("::error file=strats::empty", new Mistake("strats", 0, "empty").ForGitHub());
    }
}
