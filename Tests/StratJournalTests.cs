using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Celeste.Mod.StratJournal;
using Xunit;

namespace Celeste.Mod.StratJournal.Tests;

public class StratJournalTests
{
    static AnnotationLine Line(string text)
    {
        var line = AnnotationLine.Parse(text);
        Assert.NotNull(line);
        return line;
    }

    // a TAS from lines, its annotations' frames counted by TasScan
    static AnnotationTimeline Timeline(params string[] lines)
    {
        var scan = TasScan.Read("strat.tas", string.Join("\n", lines));
        return AnnotationTimeline.Build(scan.Parse);
    }

    [Fact]
    public void CommaArgumentsAndOptions()
    {
        var l = Line("#@ Zone, 120, -40, 135, -25, label=\"land here\", until=end");
        Assert.Null(l.Error);
        Assert.Equal("Zone", l.Kind);
        Assert.Equal(new[] { "120", "-40", "135", "-25" }, l.Args);
        Assert.Equal("land here", l.Options["LABEL"]);
        Assert.Equal("end", l.Options["until"]);
    }

    [Fact]
    public void SpacesSeparateWhenTheyComeFirstLikeCelesteTas()
    {
        var l = Line("#@ Zone 120 -40  135 -25 for=30");
        Assert.Equal(new[] { "120", "-40", "135", "-25" }, l.Args);
        Assert.Equal(" ", l.Separator);
        Assert.Equal("30", l.Options["for"]);
    }

    [Fact]
    public void QuotesKeepCommasAndEscapedQuotes()
    {
        var l = Line("#@ Text, \"Hold right, then \\\"jump\\\"\", for=20");
        Assert.Equal(new[] { "Hold right, then \"jump\"" }, l.Args);
        Assert.Equal("20", l.Options["for"]);
    }

    [Theory]
    [InlineData("@ Text, hi")]   // CelesteTAS hands over comments without their '#'
    [InlineData("#@Text,hi")]
    [InlineData("  #@ Text hi")]
    [InlineData("# @ Text, hi")]  // Celeste Studio types "# " for '#'
    [InlineData("# @Text, hi")]   // no space needed after '@'
    public void AnnotationsWithOrWithoutTheHash(string text)
    {
        Assert.Equal("Text", Line(text).Kind);
    }

    [Theory]
    [InlineData("# a note")]
    [InlineData("#Start")]
    [InlineData("lvl_1")]
    [InlineData("## @x")]
    public void OtherCommentsArentAnnotations(string text)
    {
        Assert.Null(AnnotationLine.Parse(text));
    }

    [Fact]
    public void TextJoinsItsArgumentsAndShowsForSixtyFrames()
    {
        var t = Timeline("   10", "#@ Text, Hold right, then jump", "   100,R");
        var a = Assert.Single(t.Annotations);
        Assert.Equal("Hold right, then jump", a.Text);
        Assert.Equal((10, 70), (a.Start, a.End));
        Assert.Equal(AnnotationPlace.Top, a.Place);
        Assert.Equal(("strat.tas", 2), (a.File, a.Line));
    }

    [Fact]
    public void TimingOptionsGiveTheFramesShown()
    {
        var t = Timeline(
            "console load 1 1",
            "   20",
            "#@ Text, a, for=5",
            "#@ Text, b, for=line, at=player",
            "#@ Marker, 1, 2, lead=4, until=Landing",
            "   12,R",
            "#Landing",
            "   8,R,J",
            "#@ Zone, 0, 0, 8, 8, label=end zone",
            "   30");
        Assert.Empty(t.Errors);
        var byText = t.Annotations.ToDictionary(a => a.Text);
        Assert.Equal((20, 25), (byText["a"].Start, byText["a"].End));
        Assert.Equal((20, 32), (byText["b"].Start, byText["b"].End));
        Assert.Equal(AnnotationPlace.Player, byText["b"].Place);
        Assert.Equal((16, 32), (byText[""].Start, byText[""].End));
        Assert.Equal((1f, 2f), (byText[""].X, byText[""].Y));
        Assert.Equal((40, 70), (byText["end zone"].Start, byText["end zone"].End));
        Assert.Equal(70, t.TotalFrames);
    }

    [Fact]
    public void ZoneTakesTheEdgesCelesteTasCopies()
    {
        // CelesteTAS copies a selected area as "left, top, right, bottom", right and bottom inside it
        var t = Timeline("# @Zone, 244, 34, 263, 43, updash", "   10");
        Assert.Empty(t.Errors);
        var zone = t.Annotations.Single();
        Assert.Equal((244f, 34f, 20f, 10f), (zone.X, zone.Y, zone.Width, zone.Height));
        Assert.Equal("updash", zone.Text);
        Assert.Equal(1f, Timeline("# @Zone, 5, 5, 5, 9", "   10").Annotations.Single().Width);
    }

    [Fact]
    public void TypedLineBreaksShowInEveryText()
    {
        var t = Timeline("# @Text, \"Hold, jump\\nuntil the wall\"", "# @Text, one\\ntwo\\nthree", "# @Marker, 1, 2, a\\nb",
            "# @Marker, 1, 2, label=c\\nd", "# @Zone, 1, 2, 3, 4, \"e\\nf\"", "# @Pause, 1, g\\nh", "# @Check, i\\nj", "# range: 1..2", "   10,R");
        Assert.Empty(t.Errors);
        Assert.Equal(new[] { "Hold, jump\nuntil the wall", "one\ntwo\nthree", "a\nb", "c\nd", "e\nf", "i\nj" }, t.Annotations.Select(a => a.Text));
        Assert.Equal("g\nh", Assert.Single(t.Pauses).Text);

        Assert.Equal(Mistakes.Empty("Text"), Assert.Single(Timeline("# @Text, \\n", "   10").Errors).Message);
    }

    [Fact]
    public void TextsTakeAnOffsetAndASideOfMadeline()
    {
        var t = Timeline("# @Text, a", "# @Text, b, x=-20, y=4.5", "# @Text, c, at=player", "# @Text, d, at=Player, side=left, x=3", "# @Text, e, at=player, side=Below", "   10");
        Assert.Empty(t.Errors);
        Assert.Equal(new[]
        {
            ("a", AnnotationPlace.Top, LabelSide.Above, 0f, 0f),
            ("b", AnnotationPlace.Top, LabelSide.Above, -20f, 4.5f),
            ("c", AnnotationPlace.Player, LabelSide.Above, 0f, 0f),
            ("d", AnnotationPlace.Player, LabelSide.Left, 3f, 0f),
            ("e", AnnotationPlace.Player, LabelSide.Below, 0f, 0f),
        }, t.Annotations.Select(a => (a.Text, a.Place, a.Side, a.X, a.Y)));

        string Error(string line) => Assert.Single(Timeline(line, "   10").Errors).Message;
        Assert.Equal(Mistakes.WrongValue("x", "far", "number"), Error("# @Text, a, x=far"));
        Assert.Equal(Mistakes.WrongValue("side", "under", "above, below, left, right"), Error("# @Text, a, at=player, side=under"));
        Assert.Equal(Mistakes.WrongValue("side", "left", "only with at=player"), Error("# @Text, a, side=left"));
        Assert.Equal(Mistakes.WrongValue("side", "left", "only with at=player"), Error("# @Text, a, at=bottom, side=left"));
        Assert.Equal(Mistakes.WrongValue("at", "left", "top, bottom, center, player"), Error("# @Text, a, at=left"));
    }

    [Fact]
    public void MarkerLabelsGoAboveUnlessASideIsGiven()
    {
        var t = Timeline("# @Marker, 1, 2, a", "# @Marker, 1, 2, b, side=Left", "# @Marker, 1, 2, c, side=below", "# @Marker, 1, 2, side=under", "   10");
        var bySide = t.Annotations.ToDictionary(a => a.Text, a => a.Side);
        Assert.Equal(LabelSide.Above, bySide["a"]);
        Assert.Equal(LabelSide.Left, bySide["b"]);
        Assert.Equal(LabelSide.Below, bySide["c"]);
        Assert.Equal(Mistakes.WrongValue("side", "under", "above, below, left, right"), Assert.Single(t.Errors).Message);
    }

    [Fact]
    public void PastedFoldersLoseExplorersQuotesAndOnlyOneLineIsAFolder()
    {
        Assert.Equal(@"C:\My Strats", JournalSources.PastedFolder("\"C:\\My Strats\"\r\n"));
        Assert.Equal(@"C:\strats", JournalSources.PastedFolder("  C:\\strats "));
        Assert.Null(JournalSources.PastedFolder(""));
        Assert.Null(JournalSources.PastedFolder(null));
        Assert.Null(JournalSources.PastedFolder("\"\""));
        Assert.Null(JournalSources.PastedFolder("C:\\a\nC:\\b"));
        Assert.True(JournalSources.SamePath(@"C:\Strats\", @"c:\strats"));
        Assert.False(JournalSources.SamePath(@"C:\Strats", @"C:\Strats2"));
    }

    [Fact]
    public void ZoneLabelsGoAboveUnlessASideIsGiven()
    {
        var t = Timeline("# @Zone, 1, 2, 3, 4, a", "# @Zone, 1, 2, 3, 4, b, side=right", "# @Zone, 1, 2, 3, 4, label=c, side=Below", "# @Zone, 1, 2, 3, 4, d, side=inside", "   10");
        var bySide = t.Annotations.ToDictionary(a => a.Text, a => a.Side);
        Assert.Equal(LabelSide.Above, bySide["a"]);
        Assert.Equal(LabelSide.Right, bySide["b"]);
        Assert.Equal(LabelSide.Below, bySide["c"]);
        Assert.Equal(Mistakes.WrongValue("side", "inside", "above, below, left, right"), Assert.Single(t.Errors).Message);
    }

    [Fact]
    public void StudiosSpacedFormIsTheSameAnnotation()
    {
        var t = Timeline("   20", "# @ Text, a, for=line", "   12,R");
        Assert.Empty(t.Errors);
        Assert.Equal((20, 32), (t.Annotations.Single().Start, t.Annotations.Single().End));
    }

    [Fact]
    public void KindsCheckTheirArguments()
    {
        var t = Timeline(
            "#@ Text",
            "#@ Marker, 1",
            "#@ Zone, 3, 2, 1, 4",
            "#@ Zone, 1, 2, 3, x",
            "#@ Text, hi, at=left",
            "#@ Text, hi, colour=red",
            "#@ Arrow, 1, 2",
            "#@ Text, hi, for=0",
            "#@ Text, hi, for=3, until=end",
            "#@ Strat, \"A name\"",
            "   10");
        var messages = t.Errors.Select(e => e.Message).ToList();
        Assert.Equal(9, messages.Count);
        Assert.Equal(Mistakes.Empty("Text"), messages[0]);
        Assert.Equal(1, t.Errors[0].Line);
        Assert.Equal(Mistakes.Missing("Marker", "x, y"), messages[1]);
        Assert.Equal(Mistakes.WrongValue("right", "1", ">= 3"), messages[2]);
        Assert.Equal(Mistakes.WrongValue("bottom", "x", "number"), messages[3]);
        Assert.Equal(Mistakes.WrongValue("at", "left", "top, bottom, center, player"), messages[4]);
        Assert.Equal(Mistakes.UnknownOption("Text", "colour", "at, side, x, y, for, until, lead"), messages[5]);
        Assert.Equal(Mistakes.UnknownKind("Arrow", AllKinds), messages[6]);
        Assert.Equal(Mistakes.WrongValue("for", "0", "> 0, line"), messages[7]);
        Assert.Equal(Mistakes.ForAndUntil(), messages[8]);
        Assert.Empty(t.Annotations);
    }

    static readonly string AllKinds = string.Join(", ", AnnotationKinds.All.Select(k => k.Name));

    public static TheoryData<string, string> WrongLines => new()
    {
        { "# @Crdeit, someone", Mistakes.UnknownKind("Crdeit", AllKinds) },
        { "# @", Mistakes.UnknownKind("", AllKinds) },
        { "# @Text, hi, sde=below", Mistakes.UnknownOption("Text", "sde", "at, side, x, y, for, until, lead") },
        { "# @Note, wait here, y=12 works", Mistakes.UnknownOption("Note", "y", "none") },
        { "# @Section, Jump, for=line", Mistakes.UnknownOption("Section", "for", "none") },
        { "# @Text, \"hi", Mistakes.Unreadable("Text") },
        { "# @Text(hi)", Mistakes.Unreadable("Text") },
        { "# @Text, hi, for=2, FOR=3", Mistakes.Twice("FOR") },
        { "# @Marker, 1, 2, a, label=b", Mistakes.Twice("label") },
        { "# @Section", Mistakes.Empty("Section") },
        { "# @Checkpoint", Mistakes.Empty("Checkpoint") },
        { "# @Room, \"\"", Mistakes.Empty("Room") },
        { "# @Category", Mistakes.Empty("Category") },
        { "# @Tags", Mistakes.Empty("Tags") },
        { "# @Credit", Mistakes.Empty("Credit") },
        { "# @Date", Mistakes.Empty("Date") },
        { "# @Date, last year", Mistakes.WrongValue("Date", "last year", "2026-12-14, 2026-12, 2026") },
        { "# @Note", Mistakes.Empty("Note") },
        { "# @Check, side=below", Mistakes.Empty("Check") },
        { "# @Check, x, for=0", Mistakes.WrongValue("for", "0", "> 0, line") },
        { "# @Check, x, lead=a", Mistakes.WrongValue("lead", "a", ">= 0") },
        { "# @Check, x, until=", Mistakes.Empty("until") },
        { "# @Speed", Mistakes.Empty("Speed") },
        { "# @Speed, slow", Mistakes.WrongValue("Speed", "slow", "> 0, < 5") },
        { "# @Speed, NaN", Mistakes.WrongValue("Speed", "NaN", "> 0, < 5") },
        { "# @Pause", Mistakes.Empty("Pause") },
        { "# @Pause, soon", Mistakes.WrongValue("Pause", "soon", "> 0, <= 60") },
    };

    [Theory, MemberData(nameof(WrongLines))]
    public void EachKindSaysWhatsWrongWithItsLine(string line, string error)
    {
        var wrong = Assert.IsType<WrongReading>(AnnotationKinds.Read(line));
        Assert.Equal(error, Assert.Single(wrong.Errors));
    }

    [Fact]
    public void EachKindReadsItsLine()
    {
        Assert.Null(AnnotationKinds.Read("# a comment"));
        Assert.Equal(new SpeedReading(0.25f), AnnotationKinds.Read("# @Speed, 0.25"));
        Assert.Equal(new PauseReading(2, "look at\nthe wall"), AnnotationKinds.Read("# @Pause, 2, look at\\nthe wall"));
        Assert.Equal(new SectionReading("Jump, then dash"), AnnotationKinds.Read("# @Section, Jump, then dash"));
        var check = Assert.IsType<CheckReading>(AnnotationKinds.Read("# @Check, 2f jump window, side=below, lead=5"));
        Assert.Equal(("2f jump window", LabelSide.Below, null, 5), (check.Text, check.Side, check.Duration, check.Lead));
        var credit = Assert.IsType<StratReading>(AnnotationKinds.Read("# @Credit, a, b"));
        Assert.Equal((StratField.Credit, "a, b", false), (credit.Field, credit.Value, credit.Once));
        Assert.Equal(new[] { "a", "b" }, credit.Values);
        // the name is optional, and text with = in quotes is text
        Assert.Equal("", Assert.IsType<StratReading>(AnnotationKinds.Read("# @Strat")).Value);
        Assert.Equal("y=12 works", Assert.IsType<StratReading>(AnnotationKinds.Read("# @Note, \"y=12 works\"")).Value);
        // every field of a strat has a kind
        Assert.All(Enum.GetNames<StratField>(), name => Assert.Single(AnnotationKinds.All, k => k.Name == name));
    }

    [Fact]
    public void AStratSaysEachThingAboutItselfOnce()
    {
        var e = JournalIndex.Parse("# @Room, a\n# @Room, b\n# @Tags, x\n# @Tags, y\n# @Note, one\n# @Note, two", "s.tas");
        Assert.Equal("line 2: " + Mistakes.Twice("Room"), Assert.Single(e.Errors));
        Assert.Equal(new[] { "x", "y" }, e.Tags);
        Assert.Equal("one\ntwo", e.Note);
        // an empty one is a mistake once, not a room without a name
        Assert.Equal("line 1: " + Mistakes.Empty("Room"), Assert.Single(JournalIndex.Parse("# @Room", "s.tas").Errors));
    }

    [Fact]
    public void EachMistakeIsSaidWhenItsMade()
    {
        var made = new (string Mistake, string[] Strat)[]
        {
            (Mistakes.UnknownKind("Txt", AllKinds), new[] { "# @Txt, hi", "   5,R" }),
            (Mistakes.UnknownOption("Text", "sde", "at, side, x, y, for, until, lead"), new[] { "# @Text, hi, sde=below", "   5,R" }),
            (Mistakes.UnknownOption("Pause", "for", "none"), new[] { "# @Pause, 1, for=30", "   5,R" }),
            (Mistakes.Unreadable("Text"), new[] { "# @Text, \"hi", "   5,R" }),
            (Mistakes.Unreadable("Text"), new[] { "# @Text: hi", "   5,R" }),
            (Mistakes.Empty("Room"), new[] { "# @Room", "   5,R" }),
            (Mistakes.Missing("Marker", "x, y"), new[] { "# @Marker, 1", "   5,R" }),
            (Mistakes.Missing("Zone", "left, top, right, bottom"), new[] { "# @Zone, 1, 2", "   5,R" }),
            (Mistakes.WrongValue("at", "left", "top, bottom, center, player"), new[] { "# @Text, hi, at=left", "   5,R" }),
            (Mistakes.WrongValue("Speed", "8", "> 0, < 5"), new[] { "# @Speed, 8", "   5,R" }),
            (Mistakes.Twice("for"), new[] { "# @Text, hi, for=1, for=2", "   5,R" }),
            (Mistakes.Twice("Room"), new[] { "# @Room, a", "# @Room, b", "   5,R" }),
            (Mistakes.ForAndUntil(), new[] { "# @Text, hi, for=30, until=Jump", "   5,R", "#Jump", "   5,R" }),
            (Mistakes.NoInputBelow(), new[] { "   5,R", "# @Text, hi" }),
            (Mistakes.NoLabelBelow("Jump"), new[] { "# @Text, hi, until=Jump", "   5,R" }),
            (Mistakes.NoFrameCheckerLine(), new[] { "# @Check, hi", "   5,R" }),
        };
        Assert.All(made, m => Assert.Equal(m.Mistake, Assert.Single(Timeline(m.Strat).Errors).Message));
    }

    [Fact]
    public void OnlyTimingThatWorksIsTheAuthors()
    {
        Assert.True(PlaybackFile.HasTiming(new[] { "# @Pause, 1" }));
        Assert.False(PlaybackFile.HasTiming(new[] { "# @Speed, slow", "# @Pause, soon" }));
    }

    [Fact]
    public void MistakesFoundWhenWorkingOutFrames()
    {
        var t = Timeline("#@ Text, a, until=Nowhere", "   10", "#@ Text, b");
        Assert.Equal(2, t.Errors.Count);
        Assert.Equal(Mistakes.NoLabelBelow("Nowhere"), t.Errors[0].Message);
        Assert.Equal(Mistakes.NoInputBelow(), t.Errors[1].Message);
        Assert.Equal(3, t.Errors[1].Line);
        Assert.Equal("strat.tas line 3: " + Mistakes.NoInputBelow(), t.Errors[1].ToString());
    }

    [Fact]
    public void ActiveAtKeepsStartOrderAndEnds()
    {
        var t = Timeline("#@ Text, a, for=10", "   5", "#@ Text, b, for=10", "   20");
        var active = new List<Annotation>();
        t.ActiveAt(4, active);
        Assert.Equal(new[] { "a" }, active.Select(a => a.Text));
        t.ActiveAt(7, active);
        Assert.Equal(new[] { "a", "b" }, active.Select(a => a.Text));
        t.ActiveAt(10, active);
        Assert.Equal(new[] { "b" }, active.Select(a => a.Text));
        t.ActiveAt(15, active);
        Assert.Empty(active);
    }

    [Theory]
    [InlineData("console load 1 1", "1", "1")]
    [InlineData("console load 4 lvl_c-09", "4", "c-09")]
    [InlineData("console load Celeste/7-Summit a-00 ", "Celeste/7-Summit", "a-00")]
    [InlineData("console, load2, 7, 120, -48", "7", null)]
    [InlineData("console hard 3", "3", null)]
    [InlineData("console tp 1 2", null, null)]
    public void ConsoleLoadGivesTheChapterAndRoom(string command, string area, string room)
    {
        var scan = TasScan.Read("s.tas", command + "\n   5");
        Assert.Equal((area, room), (scan.LoadArea, scan.LoadRoom));
    }

    [Fact]
    public void ScanCountsFramesLikeCelesteTas()
    {
        var scan = TasScan.Read("s.tas", "RecordCount: 3\n# start\n   5,R\n***\n  2\nRead, other, Start\n#@ Text, x\n 0,J\n   3,L,J");
        Assert.Equal(10, scan.TotalFrames);
        Assert.Equal(new[] { 0, 7 }, scan.Comments.Select(c => c.Frame));
        Assert.Equal(new[] { "start", "@ Text, x" }, scan.Comments.Select(c => c.Text));
        Assert.Equal(new[] { 2, 7 }, scan.Comments.Select(c => c.Line));
        Assert.True(scan.HasIncludes);
        Assert.Equal(3, scan.LineLength(7));
        Assert.Null(scan.SaveStateFrame);
    }

    [Fact]
    public void WorkingCopiesStandInForPublishedStratsAtTheSamePath()
    {
        string root = Path.Combine(Path.GetTempPath(), "sources");
        string published = Path.Combine(root, "fetched"), working = Path.Combine(root, "repo");
        JournalEntry At(string folder, string file) => new() { Path = Path.Combine(folder, file) };
        var entries = new List<JournalEntry>
        {
            At(published, "strats/4a/old-trail/c-09_a/a.tas"),
            At(published, "strats/4a/old-trail/c-09_a/hyper.tas"),
            At(published, "strats/7a/1500m/d-01c_b/b.tas"),
            At(published, "top.tas"),
            At(working, "strats/4a/old-trail/c-09_a/a-renamed.tas"),
            At(working, "strats/5a/start/a-00_new/new.tas"),
            At(working, "top.tas"),
            At(Path.Combine(root, "journal"), "mine.tas"),
        };
        var shown = JournalSources.Shadow(entries, published, new[] { working });
        // the whole strat folder is replaced, variations too; files at the top replace nothing
        Assert.Equal(entries.Skip(2), shown);
        Assert.Equal(new[] { false, false, true, true, true, false }, shown.Select(e => e.Local));
        // without working copies (Author Mode off) everything published shows, nothing local
        Assert.Equal(entries.Count, JournalSources.Shadow(entries, published, Array.Empty<string>()).Count);
        Assert.DoesNotContain(entries, e => e.Local);
        Assert.Null(JournalSources.StratFolder(working, Path.Combine(published, "x.tas")));
    }

    [Fact]
    public void ScanFindsTheFirstSavestateBreakpoint()
    {
        Assert.Equal(7, TasScan.Read("s.tas", "   5,R\n#***S\n  2\n***!S0.5\n  3\n***S\n  1").SaveStateFrame);
        Assert.Equal(10, TasScan.Read("s.tas", "   5,R\n***\n  5\n  ***s\n  1").SaveStateFrame);
    }

    [Fact]
    public void ScanReadsRoomLabelsAndTheStart()
    {
        var scan = TasScan.Read("s.tas",
            "console hard 7 10512.69 -7400 75.8 0\n#lvl_a-00\n   10\n#Approach\n# range: 10..14\n   12,R\n## range: 1..2\n" +
            "#lvl_a-01 (2)\n#lvl_a-00\n# fail: Dead\n   5\n# Not a label\n#Exit\n   3");
        Assert.Equal(("7", 1), (scan.LoadArea, scan.LoadSide));
        Assert.Null(scan.LoadRoom);
        Assert.Equal((10512.69f, -7400f), (scan.LoadX.Value, scan.LoadY.Value));
        // only room labels count: '#lvl_' right after the '#'
        Assert.Equal(new[] { "a-00", "a-01" }, scan.Rooms);
    }

    [Fact]
    public void SectionsAreMarkedAndUntilCanNameOne()
    {
        var t = Timeline(
            "#Invoke Player.MoveH 0",
            "#@ Section, Approach",
            "#@ Text, a, until=Exit",
            "   5",
            "#@ Section",
            "#@ Section, Exit",
            "   5");
        Assert.True(t.HasAnnotationLines);
        Assert.Equal(new[] { new Section(0, "Approach"), new Section(5, "Exit") }, t.Sections);
        Assert.Equal(Mistakes.Empty("Section"), Assert.Single(t.Errors).Message);
        Assert.Equal((0, 5), (t.Annotations[0].Start, t.Annotations[0].End));
        Assert.Null(t.SectionAt(-1));
        Assert.Equal("Approach", t.SectionAt(4));
        Assert.Equal("Exit", t.SectionAt(9));
        Assert.False(Timeline("#Start", "   5").HasAnnotationLines);
    }

    [Fact]
    public void EntryKnowsItsRoomsSectionsAndHeaderFields()
    {
        var e = JournalIndex.Parse(
            "#@ Category, ARB\n#@ Checkpoint, 1500m\n#@ Credit, someone\nconsole load 7 a-02\n#lvl_a-02\n   10\n#@ Section, Jump\n#lvl_a-03\n   5",
            "s.tas");
        Assert.Equal(("ARB", "1500m"), (e.Category, e.Checkpoint));
        Assert.Equal(new[] { "someone" }, e.Credits);
        Assert.Equal(new[] { "a-02", "a-03" }, e.Rooms);
        Assert.Equal(new[] { new Section(10, "Jump") }, e.Sections);
        Assert.Equal(("7", 0, "a-02"), (e.Area, e.Side, e.Room));
        Assert.Null(e.StartX);
        Assert.Empty(e.Errors);
    }

    [Fact]
    public void EntryReadsItsHeaderAndErrors()
    {
        var e = JournalIndex.Parse(
            "console load 1 1\n#@ Strat, \"First jump\"\n#@ Checkpoint, Start\n#@ Tags, tech, cycle\n#@ Note, Works with 2 dashes\n#@ Tex, oops\n   10,R\n#@ Text, hi\n   5\n#lvl_1",
            "7a/jump.tas", "7a");
        Assert.Equal("First jump", e.Name);
        Assert.Equal(new[] { "tech", "cycle" }, e.Tags);
        Assert.Equal("Works with 2 dashes", e.Note);
        Assert.Equal(("1", "1"), (e.Area, e.Room));
        Assert.True(e.LoadsLevel);
        var error = Assert.Single(e.Errors);
        Assert.Equal("line 6: " + Mistakes.UnknownKind("Tex", AllKinds), error);
    }

    [Fact]
    public void AnUnnamedStratIsCalledByWhatItIs()
    {
        // the file name means nothing: a strat without a name is labelled by its kinds, authors or room
        var e = JournalIndex.Parse("#@ Strat\n#@ Checkpoint, Start\n#lvl_a\n   5", "some/corner kick.tas");
        Assert.Equal("", e.Name);
        Assert.False(e.Named);
        Assert.Empty(e.Errors);
        Assert.False(e.LoadsLevel);
        Assert.Equal("a", JournalRooms.Label(e));
        Assert.Equal("someone", JournalRooms.Label(JournalIndex.Parse("#@ Strat\n#@ Credit, someone\n#lvl_a\n   5", "x.tas")));
        // a listed strat says its checkpoint
        Assert.Contains(JournalIndex.Parse("#@ Strat\n#lvl_a\n   5", "x.tas").Errors, m => m.Contains("# @Checkpoint"));
    }

    [Fact]
    public void FilesThatReadOthersSkipFrameChecks()
    {
        var e = JournalIndex.Parse("Read, setup, Start\n#@ Text, x, for=line\n#@ Text, y", "s.tas");
        Assert.Empty(e.Errors);
    }

    [Fact]
    public void JournalSkipsDotAndUnderscoreFolders()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Write(string relative, string text)
            {
                string path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }
            Write("b.tas", "console load 1 1\n   5");
            Write("7a/z.tas", "#@ Strat, Zed\n   5");
            Write("7a/a.tas", "   5");
            Write("_shared/setup.tas", "   5");
            Write(".git/x.tas", "   5");
            Write("notes.txt", "x");

            var entries = JournalIndex.Load(root);
            Assert.Equal(new[] { "b.tas", "a.tas", "z.tas" }, entries.Select(e => Path.GetFileName(e.Path)));
            Assert.Equal(new[] { "", "7a", "7a" }, entries.Select(e => e.Folder));
            Assert.True(entries[0].LoadsLevel);
            Assert.False(entries[1].LoadsLevel);
            // an extra folder's strats go under its name
            Assert.Equal(new[] { "Experiments", "Experiments/7a", "Experiments/7a" }, JournalIndex.Load(root, "Experiments").Select(e => e.Folder));
        }
        finally
        {
            Directory.Delete(root, true);
        }
        Assert.Empty(JournalIndex.Load(root));
    }

    [Fact]
    public void CheckpointSectionsFollowTheMapsEdges()
    {
        static CheckpointMap.Room Room(string name, int x, int y) => new(name, x, y, 320, 180);
        var rooms = new[]
        {
            Room("s0", 0, 0), Room("r1", 320, 0), Room("r2", 640, 0), Room("c1", 960, 0), Room("r3", 1280, 0),
            Room("below", 320, 180),      // shares r1's bottom edge
            Room("corner", 1600, 180),    // touches r3 only at a corner
            Room("island", 5000, 5000),   // only reachable by teleport
        };
        var sections = CheckpointMap.Build(rooms, new[] { ("s0", "Start"), ("c1", "Next") });
        Assert.Equal("Start", sections["s0"]);
        Assert.Equal("Start", sections["r2"]);
        Assert.Equal("Start", sections["below"]);
        Assert.Equal("Next", sections["c1"]);
        Assert.Equal("Next", sections["r3"]);
        Assert.False(sections.ContainsKey("corner"));
        Assert.False(sections.ContainsKey("island"));
    }

    [Fact]
    public void RoomsJoinWhereTheirEdgesOpen()
    {
        // 2 by 2 tiles, a row per line
        static CheckpointMap.Room Room(string name, int x, int y, string solids, int height = 16) =>
            new(name, x, y, 16, height, CheckpointMap.Room.Rows(solids));
        var rooms = new[]
        {
            Room("s0", 0, 0, "00\n00"),
            Room("open", 16, 0, "00\n11"),     // air beside s0's top row
            Room("walled", 0, 16, "11\n00"),   // solid under s0
            Room("gap", 32, 4, "00\n00", 12),  // a short room leaves a gap the game doesn't
        };
        var sections = CheckpointMap.Build(rooms, new[] { ("s0", "Start") });
        Assert.Equal("Start", sections["open"]);
        Assert.Equal("Start", sections["gap"]);
        Assert.False(sections.ContainsKey("walled"));
    }

    [Fact]
    public void SearchFiltersAndText()
    {
        var a = JournalIndex.Parse("#@ Strat, yudrop\n#@ Checkpoint, 1500 M\n#@ Tags, cycle, tech\n#@ Category, ARB, Any%\n#@ Credit, someone\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a 1500m yudrop.tas");
        a.Chapter = "The Summit";
        var b = JournalIndex.Parse("#@ Note, a door clip\n#@ Credit, author\n#@ Txt, x\nconsole load 5 b-02\n   5", "5a depths rcb - author.tas");
        b.Chapter = "Mirror Temple";
        var all = new[] { a, b };
        List<JournalEntry> Find(JournalQuery q) => JournalSearch.Find(all, q);

        Assert.Equal(new[] { a }, Find(new JournalQuery { Text = "yudrop 1500" }));
        Assert.Equal(new[] { b }, Find(new JournalQuery { Text = "DOOR" }));
        Assert.Empty(Find(new JournalQuery { Text = "yudrop door" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Chapter = "The Summit A" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Category = "any%" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Text = "TECH" }));
        Assert.Equal(new[] { b }, Find(new JournalQuery { Text = "author" }));
        // file names mean nothing, in search too
        Assert.Empty(Find(new JournalQuery { Text = "depths rcb" }));
        Assert.Equal(all, Find(new JournalQuery()));
        Assert.Equal(new[] { "Any%", "ARB" }, JournalSearch.Values(all, JournalSearch.Categories));
    }

    [Fact]
    public void OnlyAStratLineListsAFile()
    {
        var draft = JournalIndex.Parse("#@ Tags, cycle\nconsole load 7 a-00\n   5", "7a draft.tas");
        var named = JournalIndex.Parse("#@ Strat, Yudrop\n#@ Checkpoint, 1500 M\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a yudrop.tas");
        var unnamed = JournalIndex.Parse("#@ Strat\n#@ Checkpoint, 1500 M\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a unnamed.tas");
        Assert.False(draft.Listed);
        Assert.Empty(draft.Errors);
        Assert.True(named.Listed && named.Named);
        Assert.Equal("Yudrop", named.Name);
        // most strats are entries for a room, without a name
        Assert.True(unnamed.Listed);
        Assert.False(unnamed.Named);
        Assert.Empty(unnamed.Errors);
    }

    [Theory]
    [InlineData("console load 7 a-00\n#lvl_a-01\n   5", "a-01", 0)]
    [InlineData("console load 7 a-00\n   5", null, 1)]                                  // the load's room may be the one before
    [InlineData("console load 7 a-00\n#lvl_a-01\n   5\n#lvl_a-02\n   5", null, 1)]
    [InlineData("#@ Room, a-02\nconsole load 7 a-00\n#lvl_a-01\n   5\n#lvl_a-02\n   5", "a-02", 0)]
    [InlineData("#@ Room, lvl_a-00\nconsole load 7 a-00\n   5", "a-00", 0)]
    public void AStratIsAboutOneRoom(string body, string room, int errors)
    {
        var e = JournalIndex.Parse("#@ Strat\n#@ Checkpoint, Start\n" + body, "s.tas");
        Assert.Equal(room, e.StratRoom);
        Assert.Equal(errors, e.Errors.Count);
    }

    [Fact]
    public void DateAndAuthors()
    {
        var e = JournalIndex.Parse("#@ Date, 2026-12-14\n#@ Credit, a, b\n#@ Credit, c\n   5", "s.tas");
        Assert.Equal("2026-12-14", e.Date);
        Assert.Equal(new[] { "a", "b", "c" }, e.Credits);
        Assert.Single(JournalIndex.Parse("#@ Date, 14/12/2026\n   5", "s.tas").Errors);
        // a month or a year when the day isn't known; nothing else
        Assert.Equal("2019", JournalIndex.Parse("#@ Date, 2019\n   5", "s.tas").Date);
        Assert.Equal("2019-06", JournalIndex.Parse("#@ Date, 2019-06\n   5", "s.tas").Date);
        Assert.Single(JournalIndex.Parse("#@ Date, unknown\n   5", "s.tas").Errors);
        Assert.Single(JournalIndex.Parse("#@ Date, 2019-6\n   5", "s.tas").Errors);
        Assert.Equal(new[] { e }, JournalSearch.Find(new[] { e }, new JournalQuery { Text = "b" }));

        // dates: from a day, month or year on, or before it; undated strats match neither
        var undated = JournalIndex.Parse("   5", "u.tas");
        List<JournalEntry> Dated(string text) => JournalSearch.Find(new[] { e, undated }, new JournalQuery { Text = text });
        Assert.Equal(new[] { e }, Dated("after:2026-12-14"));
        Assert.Equal(new[] { e }, Dated("after:2026-12"));
        Assert.Empty(Dated("after:2026-12-15"));
        Assert.Equal(new[] { e }, Dated("before:2027"));
        Assert.Empty(Dated("before:2026-12"));
        Assert.Empty(Dated("after:2026 before:2026-12-14"));
    }

    [Fact]
    public void RoomsGroupByChapterAndCheckpoint()
    {
        JournalEntry Strat(string text, string chapter, int order, string checkpoint)
        {
            var e = JournalIndex.Parse($"#@ Strat{text}\n#@ Checkpoint, {checkpoint}", "s.tas");
            (e.Chapter, e.Resolved) = (chapter, order);
            return e;
        }
        var late = Strat("\n#lvl_c-09\n   5", "Golden Ridge", 4, "Old Trail");
        var early = Strat("\n#lvl_c-02\n   5", "Golden Ridge", 4, "Old Trail");
        var sameRoom = Strat(", Named one\n#lvl_c-09\n   5", "Golden Ridge", 4, "Old Trail");
        var start = Strat("\n#lvl_a-00\n   5", "Golden Ridge", 4, "Start");
        var city = Strat("\n#lvl_1\n   5", "Forsaken City", 1, "Start");
        var named = Strat("\n#lvl_c-04\n   5", "Golden Ridge", 4, "start");
        var order = new Dictionary<string, int> { ["Start"] = 0, ["Old Trail"] = 2 };

        var book = JournalRooms.Group(new[] { late, early, sameRoom, start, city, named }, e => e.Resolved, e => order[e.Checkpoint == "start" ? "Start" : e.Checkpoint]);
        Assert.Equal(new[] { "Forsaken City A", "Golden Ridge A" }, book.Select(c => c.Chapter));
        var ridge = book[1];
        Assert.Equal(new[] { "Start", "Old Trail" }, ridge.Checkpoints.Select(c => c.Checkpoint));
        Assert.Equal(new[] { "a-00", "c-04" }, ridge.Checkpoints[0].Rooms.Select(r => r.Room));
        Assert.Equal(new[] { "c-02", "c-09" }, ridge.Checkpoints[1].Rooms.Select(r => r.Room));
        // named strats first
        Assert.Equal(new[] { sameRoom, late }, ridge.Checkpoints[1].Rooms[1].Strats);
    }

    [Fact]
    public void StratsInARoomAreLabelledByWhatTellsThemApart()
    {
        JournalEntry Strat(string header) => JournalIndex.Parse(header + "\n#lvl_a\n   5", "s.tas");
        var labels = JournalRooms.Labels(new[]
        {
            Strat("#@ Strat, Yudrop"),
            Strat("#@ Strat\n#@ Category, Any%\n#@ Tags, cycle"),
            Strat("#@ Strat\n#@ Credit, a, b"),
            Strat("#@ Strat"),
            Strat("#@ Strat\n#@ Tags, blockless"),
            Strat("#@ Strat\n#@ Tags, blockless"),
        }, n => $"Unnamed strat {n}");
        Assert.Equal(new[] { "Yudrop", "Any%, cycle", "a, b", "Unnamed strat 4", "blockless (1)", "blockless (2)" }, labels);
    }

    [Fact]
    public void NearbyGroupsByRoomThenCheckpointThenChapter()
    {
        JournalEntry Strat(string text, string sid, string checkpoint, int side = 0)
        {
            var e = JournalIndex.Parse(checkpoint == null ? text : $"#@ Checkpoint, {checkpoint}\n{text}", "s.tas");
            (e.AreaSid, e.Side) = (sid, side);
            return e;
        }
        var inRoom = Strat("console load 7 a-00\n#lvl_a-01\n   5", "Celeste/7-Summit", "Start");
        var inCheckpoint = Strat("console load 7 b-00\n   5", "Celeste/7-Summit", "500 m");
        var inChapter = Strat("console load 7 c-00\n   5", "Celeste/7-Summit", "1000 m");
        var noCheckpoint = Strat("console load 7 d-00\n   5", "Celeste/7-Summit", null);
        var otherSide = Strat("console load 7 a-01\n   5", "Celeste/7-Summit", "500 m", side: 1);
        var otherChapter = Strat("console load 5 a-01\n   5", "Celeste/5-Temple", "500 m");
        var all = new[] { inRoom, inCheckpoint, inChapter, noCheckpoint, otherSide, otherChapter };

        var nearby = JournalSearch.Nearby(all, "Celeste/7-Summit", 0, "a-01", "500 M");
        Assert.Equal(new[] { inRoom }, nearby.Room);
        Assert.Equal(new[] { inCheckpoint }, nearby.Checkpoint);
        Assert.Equal(new[] { inChapter, noCheckpoint }, nearby.Chapter);

        // a room outside every checkpoint: only the room and the chapter
        nearby = JournalSearch.Nearby(all, "Celeste/7-Summit", 0, "a-01", null);
        Assert.Empty(nearby.Checkpoint);
        Assert.Equal(new[] { inCheckpoint, inChapter, noCheckpoint }, nearby.Chapter);
    }

    [Fact]
    public void CacheKeepsUnchangedFilesAndReadsChangedOnes()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        string index = Path.Combine(root, ".index", "journal-index.json");
        string a = Path.Combine(root, "a.tas"), b = Path.Combine(root, "b.tas"), c = Path.Combine(root, "c.tas");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(a, "#@ Strat, A\n#@ Section, Jump\n   5");
            File.WriteAllText(b, "   5");
            var folders = new[] { (root, "") };

            var first = JournalCache.Refresh(folders, JournalCache.Load(index, out string error), out bool changed, out var problems);
            Assert.True(changed);
            Assert.Null(error);
            Assert.Empty(problems);
            first[0].Chapter = "worked out";   // what the game adds
            JournalCache.Save(index, first);

            var second = JournalCache.Refresh(folders, JournalCache.Load(index, out error), out changed, out _);
            Assert.Null(error);
            Assert.False(changed);
            Assert.Equal("worked out", second[0].Chapter);
            Assert.Equal(new[] { new Section(0, "Jump") }, second[0].Sections);

            // a touched but the same keeps what was worked out; b changed is read again; c is new
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(1));
            File.WriteAllText(b, "#@ Strat, Bee\n   5");
            File.WriteAllText(c, "   5");
            var third = JournalCache.Refresh(folders, JournalCache.Load(index, out _), out changed, out _);
            Assert.True(changed);
            Assert.Equal(new[] { "A", "Bee", "" }, third.Select(e => e.Name));
            Assert.Equal("worked out", third[0].Chapter);
            Assert.Null(third[1].Chapter);
            JournalCache.Save(index, third);

            File.Delete(c);
            var fourth = JournalCache.Refresh(folders, JournalCache.Load(index, out _), out changed, out _);
            Assert.True(changed);
            Assert.Equal(2, fourth.Count);

            File.WriteAllText(index, "{\"version\": 99, \"strats\": []}");
            Assert.Empty(JournalCache.Load(index, out error));
            Assert.Contains("99", error);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    static readonly string StratPath = Path.Combine(Path.GetTempPath(), "strats", "strat.tas");
    const string PlaybackPath = "playback.tas";

    static TasScan StratScan(string[] strat) => TasScan.Read(StratPath, string.Join("\n", strat));
    static PlaybackFile FromStart(params string[] strat) => PlaybackFile.FromStart(StratPath, StratScan(strat), PlaybackPath);
    static PlaybackFile ToFrame(string[] strat, int frame, bool authorSpeeds = false) => PlaybackFile.ToFrame(StratPath, StratScan(strat), PlaybackPath, frame, authorSpeeds);

    // a playback file as CelesteTAS would parse it, when the strat's file has `onDisk`
    static TasParse Parse(PlaybackFile file, string[] onDisk) =>
        TasScan.Read(PlaybackPath, string.Join("\n", file.Lines)).Parse with { FileLines = f => f == StratPath ? onDisk : null };

    [Fact]
    public void PlaybackFileKeepsLinesBlanksBreakpointsAndFixesReads()
    {
        string folder = Path.GetDirectoryName(StratPath)!;
        string[] strat = { "console load 4 1 2", "   1", "***S", "Read, setup, Start", "Read C:/abs/x", "#@ Section, Jump", "   5,R" };
        var file = FromStart(strat);
        // the strat's breakpoint fast-forwards there, without its savestate; one at the end plays
        // on to the end
        Assert.Equal(strat.Length + 1, file.Lines.Count);
        Assert.Equal("***", file.Lines[2]);
        Assert.Equal("***0.5", FromStart("***S0.5", "   5,R").Lines[0]);
        Assert.Equal("***1", file.Lines[^1]);
        Assert.Equal("***0.5", FromStart("  ***!0.5", "   5,R").Lines[0]);
        // timing commands go, so the copy stays a draft that pauses at its end
        var timed = FromStart("   5,R", "RealTime: 0:00.085(5)", "midwaychaptertime:", "#ChapterTime: x", "TimeTravel");
        Assert.Equal(new[] { "   5,R", "", "", "#ChapterTime: x", "TimeTravel" }, timed.Lines);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Enumerable.Range(1, 5).Select(timed.StratLine));
        Assert.Equal($"Read, \"{Path.Combine(folder, "setup").Replace('\\', '/')}\", Start", file.Lines[3]);
        Assert.Equal("Read C:/abs/x", file.Lines[4]);
        // line for line, the added end mapped to no strat line
        Assert.Equal(6, file.StratLine(6));
        Assert.Equal(0, file.StratLine(file.Lines.Count));
    }

    [Fact]
    public void SeekingFastForwardsToAFrameFromASavestate()
    {
        string[] strat =
        {
            "console load 4 1 2", "   1", "  36",   // setup: 37 frames
            "#@ Speed, 0.25", "#@ Text, wall", "  13,R,Z", "***", "#@ Section, Jump", "   2,R,J", "  10,R",
        };
        var scan = TasScan.Read("s.tas", string.Join("\n", strat));
        // the savestate goes where the first annotation shows, after the setup
        Assert.Equal((6, 37), Seeking.SavePoint(scan));
        Assert.Equal((6, 3), Seeking.Locate(scan, 40));
        Assert.Equal((9, 0), Seeking.Locate(scan, 50));
        Assert.Equal((strat.Length + 1, 0), Seeking.Locate(scan, 62));

        // into a line: it's split there; the author's Speed and breakpoint go
        var file = ToFrame(strat, 40);
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  36", "", "#@ Text, wall", "***S", "  3,R,Z", "***", "  10,R,Z", "", "#@ Section, Jump", "   2,R,J", "  10,R" }, file.Lines);
        Assert.Equal(6, file.StratLine(7));
        Assert.Equal(0, file.StratLine(8));
        Assert.Equal(6, file.StratLine(9));
        Assert.Equal(8, file.StratLine(11));

        // to the start of a line, and to the end
        Assert.Equal(new[] { "***", "   2,R,J" }, ToFrame(strat, 50).Lines.Skip(9).Take(2));
        Assert.Equal("***", ToFrame(strat, 62).Lines[^1]);

        // above the savestate, CelesteTAS mustn't load it, but keeps it for later
        var early = ToFrame(strat, 10);
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  9", "***", "  27" }, early.Lines.Take(5));
        Assert.Contains("#***S", early.Lines);
        // at the savestate's own frame too: two breakpoints on one frame are one in CelesteTAS, and
        // a loaded state is already past its own
        var atSave = ToFrame(strat, 37, authorSpeeds: true);
        Assert.Equal(new[] { "#***S1", "***!", "  13,R,Z" }, atSave.Lines.Skip(5).Take(3));

        // from the start: the savestate breakpoint carries the speed of the frames above it (not
        // the Speed line's just above it), so the setup isn't fast-forwarded or slowed
        var start = FromStart(strat);
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  36", "***1", "#@ Text, wall", "#***S1", "  13,R,Z", "***", "#@ Section, Jump", "   2,R,J", "  10,R", "***0.25" }, start.Lines);

        // with the author's timing kept: a forced stop at the target, their breakpoints only after it
        var timed = ToFrame(strat, 40, authorSpeeds: true);
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  36", "", "#@ Text, wall", "***S1", "  3,R,Z", "***!", "  10,R,Z", "***", "#@ Section, Jump", "   2,R,J", "  10,R", "***0.25" }, timed.Lines);

        Assert.True(PlaybackFile.HasTiming(strat));
        Assert.False(PlaybackFile.HasTiming(new[] { "#@ Text, hi", "   5,R", "***0.5" }));

        // with Read, Repeat or Play the scan's frames aren't CelesteTAS's
        Assert.False(Seeking.CanSeek(TasScan.Read("s.tas", "Read, other\n   5,R")));
        Assert.Equal((0, 0), Seeking.SavePoint(TasScan.Read("s.tas", "#@ Text, hi\n   5,R")));
    }

    [Fact]
    public void HeldKeysRepeatAfterADelay()
    {
        var key = new KeyRepeat();
        var fired = Enumerable.Range(0, 45).Where(_ => key.Update(true)).Count();
        // the press, then frames 31, 35, 39, 43
        Assert.Equal(5, fired);
        Assert.False(key.Update(false));
        Assert.True(key.Update(true));
    }

    [Fact]
    public void PausesStopBeforeTheLineBelowThem()
    {
        var t = Timeline("console load 4 1 2", "   1", "  36", "#@ Pause, 2, look at the wall", "  13,R,Z", "# @ Pause, 0.5", "   2,R,J");
        Assert.Empty(t.Errors);
        Assert.Equal(new[] { (37, 2f, "look at the wall"), (50, 0.5f, "") }, t.Pauses.Select(p => (p.Frame, p.Seconds, p.Text)));
        Assert.Equal(50, t.PauseAt(50)?.Frame);
        Assert.Null(t.PauseAt(49));
        Assert.Empty(t.Annotations);
        Assert.True(t.HasAnnotationLines);

        Assert.Equal(Mistakes.WrongValue("Pause", "90", "> 0, <= 60"), Timeline("#@ Pause, 90", "   5,R").Errors.Single().Message);
        Assert.Equal(Mistakes.UnknownOption("Pause", "for", "none"), Timeline("#@ Pause, 1, for=line", "   5,R").Errors.Single().Message);
        Assert.Equal(Mistakes.Twice("Pause"), Timeline("#@ Pause, 1", "#@ Pause, 2", "   5,R").Errors.Single().Message);
        Assert.Equal(Mistakes.NoInputBelow(), Timeline("   5,R", "#@ Pause, 1").Errors.Single().Message);
        // the playback file leaves them be
        Assert.Equal("#@ Pause, 1", FromStart("#@ Pause, 1", "   5,R").Lines[0]);
    }

    [Fact]
    public void SpeedLinesBecomeBreakpointsCarryingTheSpeedAboveThem()
    {
        string[] strat =
        {
            "console load 4 1 2", "  36", "#@ Speed, 0.25", "  13,R,Z", "# @ Speed, 1", "#@ Section, Jump",
            "   2,R,J", "#@ Speed, 0.5", "  10,R",
        };
        // each Speed line ends the stretch above it; the end carries the last one
        var lines = FromStart(strat).Lines;
        Assert.Equal(new[] { "console load 4 1 2", "  36", "***1", "#***S1", "  13,R,Z", "***0.25", "#@ Section, Jump", "   2,R,J", "***1", "  10,R", "***0.5" }, lines);

        // without Speed lines nothing is added
        Assert.Equal(2, FromStart("console load 4 1 2", "  36").Lines.Count);

        // wrong ones are mistakes in the timeline and stay comments in the playback file
        Assert.Empty(Timeline("#@ Speed, 0.25", "   5,R").Errors);
        Assert.Equal(Mistakes.WrongValue("Speed", "8", "> 0, < 5"), Timeline("#@ Speed, 8", "   5,R").Errors.Single().Message);
        Assert.Equal(Mistakes.UnknownOption("Speed", "for", "none"), Timeline("#@ Speed, 0.5, for=line", "   5,R").Errors.Single().Message);
        Assert.Equal("#@ Speed, slow", FromStart("#@ Speed, slow", "   5,R").Lines[0]);
    }

    [Fact]
    public void MarkedFrameCheckerLinesShowTheirTextForTheLineBelow()
    {
        var t = Timeline(
            "console load 4 1 2", "   1", "  36", "***", "   4,R,Z",
            "#@ Check, a", "# range: 10..12", "  12,R",
            "# range: 0..4", "#@ Check, b", "   0,R,D",
            "#@ Check, \"hold left until the corner\"", "# until: X < 4177", "# timeout: 16", "  32,L",
            "# range: 3..5", "   4,L",                        // not marked: hidden
            "#@ Check, c", "# range: -10..10", "Invoke Player.MoveH 0",
            "#@ Check, d", "## range: 1..2", "# fail: Y > -1140", "   6,L",
            "#@ Check, e", "   9,R",                        // no Frame Checker line: a mistake
            "#@ Check", "# range: 1..2", "   2,R");       // no text: a mistake
        Assert.Equal(new[]
        {
            ("a", 41, 71),
            ("b", 53, 83),
            ("hold left until the corner", 53, 85),
            ("c", 89, 119),
            ("d", 89, 119),
        }, t.Annotations.Select(a => (a.Text, a.Start, a.End)));
        Assert.All(t.Annotations, a => Assert.IsType<CheckKind>(a.Kind));
        // the frames of the input each checks, for the playback bar (none for a command line)
        Assert.Equal(new[] { (41, 12), (53, 0), (53, 32), (89, 0), (89, 6) }, t.Annotations.Select(a => (a.Anchor, a.CheckedFrames)));
        Assert.Equal(new[] { (27, Mistakes.Empty("Check")), (25, Mistakes.NoFrameCheckerLine()) },
            t.Errors.Select(e => (e.Line, e.Message)));

        Assert.Empty(Timeline("# range: 1..2", "   2,R").Annotations);
    }

    // a Frame Checker export like the ones it writes: two blocks per trial, the last one the end
    static string Export(int start, int end, string keys, params int[] values) =>
        "# FrameChecker Export\n# AreaSID=Celeste/4-GoldenRidge\n# AreaMode=0\n# NumColumns=1\n"
        + "TrialID,VariableIndex,StartValue,EndValue,Value,InputString,X,Y,SpeedX,SpeedY,State,Frames\n"
        + string.Concat(values.Select((v, trial) =>
            $"{trial},0,{start},{end},{v},\"{keys}\",8300.5,-3460,90,0,0,{70 + v}\n{trial},1,0,0,0,,8420,-3470,90,-40,0,{100 + v}\n"));

    static readonly string[] Strat = { "console load 4 8196 -3460", "   1", "  36", "#@ Check, x", "# range: 13..14", "  13,R,Z", "## range: 1..2", "  20,R", "# until: WallR", "  17,R" };

    [Fact]
    public void FrameCheckerExportsAreReadAndMatchedToTheStrat()
    {
        var run = FrameCheckerRun.Parse(Export(13, 14, "R,Z", 13, 14), out string error);
        Assert.Null(error);
        Assert.Equal(("Celeste/4-GoldenRidge", 0, 1, 2), (run.AreaSid, run.AreaMode, run.Columns, run.Trials.Count));
        Assert.Equal(new[] { (13, 14, "R,Z") }, run.Ranges());
        Assert.Equal(new TrialBlock(1, 0, 13, 14, 14, "R,Z", 8300.5f, -3460), run.Trials[1].Ends[0]);

        var ranges = FrameCheckerRun.RangesIn(Strat);
        Assert.Equal(new[] { new TasRange(13, 14, "R,Z", 5) }, ranges);
        Assert.Null(run.Mismatch(ranges));
        Assert.Contains("range 1 is 12..14", FrameCheckerRun.Parse(Export(12, 14, "R,Z", 13), out _).Mismatch(ranges));
        Assert.Contains("on \"R,J\"", FrameCheckerRun.Parse(Export(13, 14, "R,J", 13), out _).Mismatch(ranges));
        Assert.Contains("varied 1 lines, the strat has 0", run.Mismatch(new List<TasRange>()));
        Assert.Null(FrameCheckerRun.Parse("TrialID,X\n0,1", out error));
        Assert.Equal("not a Frame Checker export", error);

        // a range written high to low is the same range
        Assert.Null(run.Mismatch(FrameCheckerRun.RangesIn(Strat.Select(l => l.Replace("13..14", "14..13")).ToList())));
        // a trial with a row missing or twice
        Assert.Null(FrameCheckerRun.Parse(Export(13, 14, "R,Z", 13) + "0,0,13,14,13,\"R,Z\",0,0,0,0,0,1\n", out error));
        Assert.Equal("trial 0 doesn't have one row for each range", error);
    }

    [Fact]
    public void AStratUsesTheExperimentCsvBesideIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "old trail blockless"), strat = Path.Combine(folder, "strat.tas"), csv = Path.Combine(folder, "experiment.csv");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllLines(strat, Strat);
            File.WriteAllText(csv, Export(13, 14, "R,Z", 13, 14));
            var entries = JournalCache.Refresh(new[] { (root, "") }, new(), out _, out _);
            var e = Assert.Single(entries);
            Assert.DoesNotContain(e.Errors, x => x.Contains("experiment.csv"));

            // a new experiment.csv is noticed without the strat changing, and one that doesn't fit says why
            var cache = entries.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(csv, Export(10, 12, "R", 11));
            var again = JournalCache.Refresh(new[] { (root, "") }, cache, out bool changed, out _);
            Assert.True(changed);
            Assert.Contains("experiment.csv doesn't fit: range 1 is 10..12 there, 13..14 in the strat", again[0].Errors);

            // one strat per folder: with two, the csv belongs to neither
            File.WriteAllText(csv, Export(13, 14, "R,Z", 13));
            File.WriteAllLines(Path.Combine(folder, "variant.tas"), Strat);
            Assert.Contains(JournalIndex.Read(strat, "").Errors, x => x == Mistakes.ResultsShared("experiment.csv"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    static TasScan Scan(params string[] lines) => TasScan.Read("strat.tas", string.Join("\n", lines));

    [Theory]
    [InlineData("console load 4 c-09", null)]
    [InlineData("console load Celeste/4-GoldenRidge c-09", null)]
    [InlineData("console hard 4 c-09", "experiment.csv doesn't fit: it's for side A, the strat is on side B")]
    [InlineData("console load 5 c-09", "experiment.csv doesn't fit: it's for Celeste/4-GoldenRidge, the strat loads 5")]
    [InlineData("console load Me/Map/1 c-09", "experiment.csv doesn't fit: it's for Celeste/4-GoldenRidge, the strat loads Me/Map/1")]
    [InlineData("console load 10", "experiment.csv doesn't fit: it's for Celeste/4-GoldenRidge, the strat loads 10")]
    // a file another one Reads says neither
    [InlineData("", null)]
    public void ResultsFitTheChapterAndSideTheStratLoads(string load, string problem)
    {
        var fit = StratResults.Parse(Export(13, 14, "R,Z", 13, 14)).For(Scan(Strat.Skip(1).Prepend(load).ToArray()));
        Assert.Equal(problem, fit.Problem);
        Assert.Equal(problem == null, fit.Run != null);
    }

    [Fact]
    public void ResultsThatDontFitGiveNothingButTheReason()
    {
        const string durations = "TrialID,6,10\n0,13,17\n1,14,16\n";
        var results = StratResults.Parse(Export(13, 14, "R,Z", 13, 14), durations);
        var fit = results.For(Scan(Strat));
        Assert.Null(fit.Problem);
        Assert.Equal((2, 2), (fit.Run.Trials.Count, fit.Durations.Trials.Count));

        // a changed range, then a changed key: neither the results nor the durations
        foreach (var (from, to) in new[] { ("13..14", "13..15"), ("  13,R,Z", "  13,R,J") })
        {
            var changed = results.For(Scan(Strat.Select(l => l.Replace(from, to)).ToArray()));
            Assert.StartsWith("experiment.csv doesn't fit: range 1 is", changed.Problem);
            Assert.Equal((null, null), (changed.Run, changed.Durations));
        }

        // durations that don't fit leave the results
        var without = StratResults.Parse(Export(13, 14, "R,Z", 13, 14), "TrialID,6,9\n0,13,17\n1,14,16\n").For(Scan(Strat));
        Assert.StartsWith("experiment_durations.csv doesn't fit: its lines (6, 9)", without.Problem);
        Assert.NotNull(without.Run);
        Assert.Null(without.Durations);

        // a trial's lines still fit, so another can be picked from it
        Assert.Null(results.For(Scan(fit.Durations.Apply(Strat, 1))).Problem);

        var damaged = StratResults.Parse("nonsense").For(Scan(Strat));
        Assert.Equal("experiment.csv doesn't fit: not a Frame Checker export", damaged.Problem);
        // why is for the log
        Assert.Equal(Mistakes.ResultsDontFit("experiment.csv"), damaged.Shown);
        Assert.Equal(Mistakes.ResultsDontFit("experiment_durations.csv"), without.Shown);
    }

    [Fact]
    public void AMistakeIsWrappedUnderItsPlace()
    {
        var error = new AnnotationError("folder/strat.tas", 12, "range 1 is 13..14 there, 13..15 in the strat");
        Assert.Equal("strat.tas line 12:\n  range 1 is 13..14\n  there, 13..15 in the\n  strat", error.InLines(22));
        Assert.Equal("strat.tas line 12:\n  range 1 is 13..14 there, 13..15 in the strat", error.InLines(46));
        // a word longer than a line isn't cut
        Assert.Equal("strat.tas:\n  a\n  Celeste/4-GoldenRidge", new AnnotationError("strat.tas", 0, "a Celeste/4-GoldenRidge").InLines(10));
    }

    [Fact]
    public void ListingAndPlayingJudgeTheSameFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "sj-results-" + Guid.NewGuid().ToString("N"));
        string strat = Path.Combine(root, "strat.tas"), csv = Path.Combine(root, StratResults.FileName);
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllLines(strat, Strat);
            Assert.Equal(0, StratResults.StampOf(strat));
            Assert.Equal((null, null), (StratResults.Beside(strat).Path, StratResults.Beside(strat).For(Scan(Strat)).Problem));

            // the B-side's: a mistake either way, though the file is there for Frame Checker to draw
            File.WriteAllText(csv, Export(13, 14, "R,Z", 13).Replace("AreaMode=0", "AreaMode=1"));
            var beside = StratResults.Beside(strat);
            string problem = beside.For(Scan(Strat)).Problem;
            Assert.Contains("it's for side B", problem);
            Assert.Contains(problem, JournalIndex.Read(strat, "").Errors);
            Assert.Equal((csv, StratResults.StampOf(strat)), (beside.Path, beside.Stamp));

            // in use by another program: said, and read again next time
            using (File.Open(csv, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                beside = StratResults.Beside(strat);
                Assert.Equal(Mistakes.ResultsUnreadable(Assert.Throws<IOException>(() => File.ReadAllText(csv)).Message), beside.For(Scan(Strat)).Problem);
                Assert.NotEqual(StratResults.StampOf(strat), beside.Stamp);
            }

            // two strats there: it's neither's, and Frame Checker isn't given it
            long alone = StratResults.StampOf(strat);
            File.WriteAllLines(Path.Combine(root, "other.tas"), Strat);
            Assert.NotEqual(alone, StratResults.StampOf(strat));
            beside = StratResults.Beside(strat);
            Assert.Equal(Mistakes.ResultsShared("experiment.csv"), beside.For(Scan(Strat)).Problem);
            Assert.Null(beside.Path);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void DurationsFitTheStratAndPlayEachTrial()
    {
        var run = FrameCheckerRun.Parse(Export(13, 14, "R,Z", 13, 14), out _);
        // Strat varies line 6 (its range) and line 10 (its until); line 8's range is switched off
        var durations = FrameCheckerDurations.Parse("TrialID,6,10\n0,13,17\n1,14,16\n", out string error);
        Assert.Null(error);
        Assert.Null(durations.Mismatch(Strat, run));
        var played = durations.Apply(Strat, 1);
        Assert.Equal(("  14,R,Z", "  16,R"), (played[5], played[9]));
        Assert.Equal(Strat.Where((_, i) => i != 5 && i != 9), played.Where((_, i) => i != 5 && i != 9));

        Assert.Contains("aren't the strat's range and until lines (6, 10)", FrameCheckerDurations.Parse("TrialID,7,10\n0,13,17\n1,14,16", out _).Mismatch(Strat, run));
        Assert.Contains("it has 1 trials, experiment.csv has 2", FrameCheckerDurations.Parse("TrialID,6,10\n0,13,17", out _).Mismatch(Strat, run));
        Assert.Equal("trial 0 has 14 frames on line 6, experiment.csv has 13", FrameCheckerDurations.Parse("TrialID,6,10\n0,14,17\n1,13,16", out _).Mismatch(Strat, run));
        Assert.Null(FrameCheckerDurations.Parse("TrialID,6,10\n0,13", out error));
        Assert.Equal("row 2 isn't a trial", error);
        Assert.Null(FrameCheckerDurations.Parse("# FrameChecker Export", out error));
        Assert.Equal("not a Frame Checker durations file", error);
    }

    [Fact]
    public void AStratWithDurationsBesideItHasVariations()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "blockless"), strat = Path.Combine(folder, "strat.tas"), durations = Path.Combine(folder, FrameCheckerDurations.FileName);
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllLines(strat, Strat);
            File.WriteAllText(Path.Combine(folder, "experiment.csv"), Export(13, 14, "R,Z", 13, 14));
            File.WriteAllText(durations, "TrialID,6,10\n0,13,17\n1,14,16\n");
            var entries = JournalCache.Refresh(new[] { (root, "") }, new(), out _, out _);
            Assert.Empty(Assert.Single(entries).Errors);

            // a changed durations file is noticed without the strat changing, and one that doesn't fit is a mistake
            var cache = entries.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(durations, "TrialID,6,9\n0,13,17\n1,14,16\n");
            var again = JournalCache.Refresh(new[] { (root, "") }, cache, out bool changed, out _);
            Assert.True(changed);
            Assert.Contains(again[0].Errors, e => e.StartsWith("experiment_durations.csv doesn't fit: its lines (6, 9)"));

            // open in another program, it's a mistake of a strat that's still read, and read again later
            File.WriteAllText(durations, "TrialID,6,10\n0,13,17\n1,14,16\n");
            cache = again.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
            string inUse;
            using (File.Open(durations, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                again = JournalCache.Refresh(new[] { (root, "") }, cache, out _, out _);
                inUse = Assert.Throws<IOException>(() => File.ReadAllText(durations)).Message;
            }
            Assert.Null(again[0].ReadError);
            Assert.Contains(Mistakes.ResultsUnreadable(inUse), again[0].Errors);
            cache = again.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
            Assert.Empty(JournalCache.Refresh(new[] { (root, "") }, cache, out _, out _)[0].Errors);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ATrialCanPlayALineForNoFrames()
    {
        var strat = new[] { "console load 4", "  5", "# range: 0..1", "  1,R,Z", "  9" };
        var run = FrameCheckerRun.Parse(Export(0, 1, "R,Z", 0, 1), out _);
        var durations = FrameCheckerDurations.Parse("TrialID,4\n0,0\n1,1\n", out _);
        Assert.Null(durations.Mismatch(strat, run));
        // the lines as that trial plays them still fit, so another can be picked
        var none = durations.Apply(strat, 0);
        Assert.Equal("  0,R,Z", none[3]);
        Assert.Null(durations.Mismatch(none, run));
        Assert.Equal(strat, durations.Apply(none, 1));

    }

    [Fact]
    public void VariationsPlayTheSameUpToTheFirstLineThatDiffers()
    {
        static TasScan Scan(params string[] lines) => TasScan.Read("s.tas", string.Join("\n", lines));
        var written = Scan("  5", "# range: 0..14", "  13,R,Z", "  20,R");
        Assert.Equal(5, written.SameUntil(Scan("  5", "# range: 0..14", "  14,R,Z", "  20,R")));
        Assert.Equal(5, written.SameUntil(Scan("  5", "# range: 0..14", "  0,R,Z", "  20,R")));
        Assert.Equal(18, written.SameUntil(Scan("  5", "# range: 0..14", "  13,R,Z", "  19,R")));
        Assert.Equal(38, written.SameUntil(written));
    }

    [Fact]
    public void PickingAValueKeepsTheOtherRangesWhenItCan()
    {
        var run = FrameCheckerRun.Parse(TwoRangeExport((13, 1), (13, 2), (14, 1), (14, 3)), out _);
        Assert.Equal(new[] { 13, 2 }, run.Trials[1].Ends.Select(b => b.Value));
        // the other range's value stays when that pair worked, else the first trial that keeps the most
        Assert.Equal(2, run.Pick(new[] { 13, 1 }, 0, 14));
        Assert.Equal(2, run.Pick(new[] { 13, 2 }, 0, 14));
        Assert.Equal(1, run.Pick(new[] { 13, 1 }, 1, 2));
        Assert.Equal(3, run.Pick(new[] { 13, 1 }, 1, 3));
        Assert.Null(run.Pick(new[] { 13, 1 }, 1, 4));

        // a range's ends: one per value, from trials with the values before it
        Assert.Equal(new[] { (13, 8229f, -3463f), (14, 8230f, -3463f) }, run.Ends(new[] { 13, 1 }, 0));
        Assert.Equal(new[] { (1, 8355f, -3415f), (3, 8357f, -3415f) }, run.Ends(new[] { 14, 1 }, 1));
    }

    // an export that varied two lines (R,Z 13..14 and R,D 1..3), one trial per pair of values
    static string TwoRangeExport(params (int RZ, int RD)[] trials) =>
        "# FrameChecker Export\n# AreaSID=Celeste/4-GoldenRidge\n# AreaMode=0\n# NumColumns=2\n"
        + "TrialID,VariableIndex,StartValue,EndValue,Value,InputString,X,Y,SpeedX,SpeedY,State,Frames\n"
        + string.Concat(trials.Select((v, trial) =>
            $"{trial},0,13,14,{v.RZ},\"R,Z\",{8216 + v.RZ},-3463,240,0,2,{86 + v.RZ}\n"
            + $"{trial},1,1,3,{v.RD},\"R,D\",{8340 + v.RZ + v.RD},-3415,335,15,0,{120 + v.RZ + v.RD}\n"
            + $"{trial},2,0,0,0,,8450,-3410,293,150,0,141\n"));

    static readonly string[] WindowStrat =
    {
        "console load 4 8196 -3460", "   1", "  36",
        "#@ Check, \"jump\"", "# range: 13..14", "  13,R,Z",
        "#@ Check, \"2f window\"", "# range: 1..3", "   1,R,D",
        "  10,R",
    };

    static AnnotationTimeline WindowTimeline(string csv, params string[] lines)
    {
        var scan = TasScan.Read("strat.tas", string.Join("\n", lines));
        var run = csv == null ? null : StratResults.Parse(csv).For(scan).Run;
        return AnnotationTimeline.Build(scan.Parse, _ => run);
    }

    [Fact]
    public void ChecksShowWhereEachValueEnds()
    {
        // the strat plays 13 and 1; 14 only worked with 2, and 3 was never written
        var t = WindowTimeline(TwoRangeExport((13, 1), (14, 2), (13, 2)), WindowStrat);
        Assert.Empty(t.Errors);
        Assert.False(t.RangeWithoutResults);
        var (rz, rd) = (t.Annotations[0], t.Annotations[1]);
        Assert.Equal("jump", rz.Text);
        Assert.Equal("2f window", rd.Text);
        // where each value ends its line, with the strat's values before it
        Assert.Equal(new[] { (13, 8229f, -3463f), (14, 8230f, -3463f) }, rz.Ends);
        Assert.Equal(new[] { (1, 8354f, -3415f), (2, 8355f, -3415f) }, rd.Ends);
        Assert.Equal((37, 67), (rz.Start, rz.End));

        // without results: at the bottom, and the journal is told
        var bare = WindowTimeline(null, WindowStrat);
        Assert.Empty(bare.Errors);
        Assert.True(bare.RangeWithoutResults);
        Assert.Equal("jump", bare.Annotations[0].Text);
        Assert.Null(bare.Annotations[0].Ends);

        // as with results that don't fit; a check with no range needs none
        var other = WindowTimeline(Export(13, 14, "R,Z", 13), WindowStrat);
        Assert.Empty(other.Errors);
        Assert.Null(other.Annotations[0].Ends);
        var untilOnly = WindowTimeline(null, "#@ Check, x", "# until: WallR", "   5,R");
        Assert.Empty(untilOnly.Errors);
        Assert.False(untilOnly.RangeWithoutResults);
    }

    // everything a strat's timeline shows, for comparing two
    static List<string> Shown(AnnotationTimeline t) => t.Annotations
        .Select(a => $"{a.Kind.GetType().Name} {a.File}:{a.Line} {a.Start}-{a.End} at {a.Anchor} checks {a.CheckedFrames} ends {(a.Ends == null ? 0 : a.Ends.Count)} \"{a.Text}\"")
        .Concat(t.Errors.Select(e => $"{e.File} {e}")).Concat(t.Sections.Select(x => x.ToString())).Concat(t.Pauses.Select(x => x.ToString()))
        .Append($"{t.TotalFrames} frames").ToList();

    static readonly string[] AnnotatedStrat =
    {
        "console load 4 8196 -3460", "   1", "  36",
        "# @Section, Jump", "# @Speed, 0.5", "# @Text, wall, for=line", "# @Check, \"jump\"", "# range: 13..14", "  13,R,Z",
        "***", "# @Pause, 1, look", "# @Text, until, until=land", "# @Check, \"2f window\"", "# range: 1..3", "   1,R,D",
        "# @Text, wrong, for=nothing", "RealTime: 0:00.850(50)", "# land", "# @Text, last, for=line", "  10,R",
    };

    // however it's played, a playback file's annotations are those of the strat as it plays
    static void PlaysAsTheStrat(string[] playing, string[] onDisk)
    {
        var run = FrameCheckerRun.Parse(TwoRangeExport((13, 1), (14, 2), (13, 2)), out _);
        var scan = TasScan.Read(StratPath, string.Join("\n", playing));
        var expected = Shown(AnnotationTimeline.Build(scan.Parse, _ => run));
        var files = Enumerable.Range(0, scan.TotalFrames + 1)
            .SelectMany(frame => new[] { ToFrame(playing, frame), ToFrame(playing, frame, authorSpeeds: true) })
            .Append(FromStart(playing));
        foreach (var file in files)
        {
            var parse = file.AsStrat(Parse(file, onDisk));
            // none of the lines added to it
            Assert.All(parse.Comments, c => Assert.InRange(c.Line, 1, playing.Length));
            Assert.Equal(expected, Shown(AnnotationTimeline.Build(parse, _ => run)));
        }
    }

    [Fact]
    public void AnnotationsStayTheStratsWhereverASeekStops()
    {
        // four texts and two checks, less the wrong one
        var t = Timeline(AnnotatedStrat);
        Assert.Equal(5, t.Annotations.Count);
        Assert.Single(t.Errors);
        PlaysAsTheStrat(AnnotatedStrat, AnnotatedStrat);
    }

    [Fact]
    public void ChecksAreReadFromTheLinesThatPlay()
    {
        // a variation, with the strat as written in its file
        var varied = AnnotatedStrat.ToArray();
        (varied[8], varied[14]) = ("  14,R,Z", "   2,R,D");
        PlaysAsTheStrat(varied, AnnotatedStrat);
        // the strat edited, or gone, since it started playing
        PlaysAsTheStrat(AnnotatedStrat, AnnotatedStrat.Prepend("# a new first line").ToArray());
        PlaysAsTheStrat(AnnotatedStrat, null);
    }

    [Fact]
    public void CommentsOfFilesAStratReadsKeepTheirOwnLines()
    {
        var file = FromStart("Read, setup", "   5,R");
        string[] setup = { "# @Text, hi" };
        var read = new TasComment(0, "setup.tas", 1, "@Text, hi");
        var parse = file.AsStrat(new TasParse(new[] { read, new TasComment(3, PlaybackPath, 2, "end") }, 8, _ => 5, f => f == "setup.tas" ? setup : null));
        Assert.Equal(new[] { read, new TasComment(3, StratPath, 2, "end") }, parse.Comments);
        Assert.Same(setup, parse.FileLines("setup.tas"));
        Assert.Equal((8, 5), (parse.Frames, parse.LineLength(0)));
    }

    [Fact]
    public void ChecksGoOnTheSideTheyAskFor()
    {
        string[] strat =
        {
            "console load 4 8196 -3460", "   1", "  36",
            "# @Check, x, side=left", "# range: 13..14", "  13,R,Z",
            "# @Check, \"then down\", side=below", "# range: 1..3", "   1,R,D",
            "  10,R",
        };
        var t = WindowTimeline(TwoRangeExport((13, 1), (14, 2), (13, 2)), strat);
        Assert.Empty(t.Errors);
        Assert.False(t.RangeWithoutResults);
        var (rz, rd) = (t.Annotations[0], t.Annotations[1]);
        Assert.Equal(("x", LabelSide.Left), (rz.Text, rz.Side));
        Assert.Equal(new[] { (13, 8229f, -3463f), (14, 8230f, -3463f) }, rz.Ends);
        Assert.Equal(("then down", LabelSide.Below), (rd.Text, rd.Side));
        Assert.NotNull(rd.Ends);

        Assert.Equal(LabelSide.Above, WindowTimeline(null, "# @Check, x", "# range: 1..2", "   2,R").Annotations.Single().Side);
        Assert.Equal(Mistakes.WrongValue("side", "up", "above, below, left, right"), WindowTimeline(null, "# @Check, x, side=up", "# range: 1..2", "   2,R").Errors.Single().Message);
        Assert.Equal(Mistakes.UnknownOption("Check", "at", "side, for, until, lead"), WindowTimeline(null, "# @Check, x, at=top", "# range: 1..2", "   2,R").Errors.Single().Message);
    }

    [Fact]
    public void ChecksTakeTheTimingOptionsOfOtherAnnotations()
    {
        // the line starts on frame 37 and lasts 13 frames: 30 by default
        Assert.Equal((37, 67), Frames(WindowTimeline(null, "console load 4 1 2", "   1", "  36", "# @Check, x", "# range: 13..14", "  13,R,Z", "  40,R")));
        Assert.Equal((17, 67), Frames(WindowTimeline(null, "console load 4 1 2", "   1", "  36", "# @Check, x, lead=20", "# range: 13..14", "  13,R,Z", "  40,R")));
        Assert.Equal((37, 42), Frames(WindowTimeline(null, "console load 4 1 2", "   1", "  36", "# @Check, x, for=5", "# range: 13..14", "  13,R,Z", "  40,R")));
        Assert.Equal((27, 60), Frames(WindowTimeline(null, "console load 4 1 2", "   1", "  36", "# @Check, x, lead=10, until=Land", "# range: 13..14", "  13,R,Z", "  10,R", "#Land", "  30,R")));
        var wrong = WindowTimeline(null, "console load 4 1 2", "   1", "  36", "# @Check, x, until=Nowhere", "# range: 13..14", "  13,R,Z");
        Assert.Equal(Mistakes.NoLabelBelow("Nowhere"), wrong.Errors.Single().Message);
        Assert.Equal(4, wrong.Errors.Single().Line);

        static (int, int) Frames(AnnotationTimeline t)
        {
            Assert.Empty(t.Errors);
            var a = t.Annotations.Single();
            return (a.Start, a.End);
        }
    }

    [Fact]
    public void ARangeCheckWithoutAnExportIsAMistakeOnTheStratsPage()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N")), strat = Path.Combine(folder, "strat.tas");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllLines(strat, WindowStrat);
            Assert.Contains(JournalIndex.Read(strat, "").Errors, e => e.Contains("placed by the Frame Checker results"));
            File.WriteAllText(Path.Combine(folder, "experiment.csv"), TwoRangeExport((13, 1)));
            var e = JournalIndex.Read(strat, "");
            Assert.Empty(e.Errors);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // a release zip with these files, built in memory
    static MemoryStream Release(params (string Path, string Text)[] files)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
                using (var writer = new StreamWriter(archive.CreateEntry(name).Open()))
                    writer.Write(text);
        zip.Position = 0;
        return zip;
    }

    [Fact]
    public void FetchReadsOnlyARepositorysLatestRelease()
    {
        Assert.Equal("https://github.com/someone/Strats/releases/latest/download/strats.zip", JournalFetch.ReleaseUrl(" someone/Strats "));
        Assert.Null(JournalFetch.ReleaseUrl("someone"));
        Assert.Null(JournalFetch.ReleaseUrl("a/b/c"));
        Assert.Null(JournalFetch.ReleaseUrl("someone/../x"));
        Assert.Null(JournalFetch.ReleaseUrl("https://example.com/x"));
        Assert.Null(JournalFetch.ReleaseUrl(null));
    }

    [Fact]
    public void ReleasesUnpackInsideTheirFolderWithAManifest()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            string into = Path.Combine(root, "fetched.new");
            Assert.Null(JournalFetch.Unpack(Release(("manifest.json", "{\"minVersion\": \"0.2.0\"}"), ("strats/4a/a/a.tas", "   5")), into));
            Assert.True(File.Exists(Path.Combine(into, "strats", "4a", "a", "a.tas")));
            Assert.Equal(new Version(0, 2, 0), JournalFetch.MinVersion(into, out string problem));
            Assert.Null(problem);

            Assert.Contains("outside its folder", JournalFetch.Unpack(Release(("../escape.tas", "x")), into));
            Assert.False(File.Exists(Path.Combine(root, "escape.tas")));

            JournalFetch.Unpack(Release(("strats/a.tas", "x")), into);
            Assert.Null(JournalFetch.MinVersion(into, out problem));
            Assert.Contains("no manifest.json", problem);
            JournalFetch.Unpack(Release(("manifest.json", "{\"minVersion\": 2}")), into);
            JournalFetch.MinVersion(into, out problem);
            Assert.Contains("no minVersion", problem);
            JournalFetch.Unpack(Release(("manifest.json", "not json")), into);
            JournalFetch.MinVersion(into, out problem);
            Assert.Contains("isn't JSON", problem);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AReleaseIsComparedByStratThenSwappedInWhole()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            string published = Path.Combine(root, "fetched"), release = JournalFetch.ReleasePath(published);
            Assert.True(JournalFetch.Empty(published));
            JournalFetch.Unpack(Release(("manifest.json", "{}"), ("strats/notes.txt", "x")), published);
            Assert.True(JournalFetch.Empty(published));
            JournalFetch.Unpack(Release(("strats/kept/kept.tas", "   5"), ("strats/changed/changed.tas", "   5"), ("strats/csv/csv.tas", "   5"),
                ("strats/csv/experiment.csv", "a"), ("strats/gone/gone.tas", "   5")), published);
            JournalFetch.Unpack(Release(("manifest.json", "{}"), ("strats/kept/kept.tas", "   5"), ("strats/changed/changed.tas", "   6"), ("strats/csv/csv.tas", "   5"),
                ("strats/csv/experiment.csv", "b"), ("strats/new/new.tas", "   5")), release);
            Assert.Equal(new JournalFetch.Changes(Added: 1, Updated: 2, Removed: 1), JournalFetch.Compare(published, release));
            Assert.Equal(new JournalFetch.Changes(1, 0, 0), JournalFetch.Compare(Path.Combine(root, "nothing"), Path.Combine(published, "strats", "kept")));

            Assert.False(JournalFetch.Empty(published));
            JournalFetch.Swap(release, published);
            Assert.False(Directory.Exists(release));
            Assert.True(File.Exists(Path.Combine(published, "strats", "new", "new.tas")));
            Assert.False(Directory.Exists(Path.Combine(published, "strats", "gone")));
            Assert.False(Directory.Exists(published + ".old"));

            // a swap cut short: the old folder comes back
            Directory.Move(published, published + ".old");
            JournalFetch.Recover(published);
            Assert.True(File.Exists(Path.Combine(published, "strats", "new", "new.tas")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // as a virus scanner does with files that were just unpacked
    static FileStream Hold(string folder) => File.Open(Path.Combine(folder, "strats", "a", "a.tas"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    [Fact]
    public void AFolderStillHeldIsSwappedInOnceItsLetGo()
    {
        string root = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            string published = Path.Combine(root, "fetched"), release = JournalFetch.ReleasePath(published), strat = Path.Combine(published, "strats", "a", "a.tas");
            JournalFetch.Unpack(Release(("strats/a/a.tas", "old")), published);
            JournalFetch.Unpack(Release(("strats/a/a.tas", "new")), release);
            if (OperatingSystem.IsWindows())
                using (Hold(release))
                {
                    Assert.Throws<IOException>(() => JournalFetch.Swap(release, published));
                    Assert.Equal("old", File.ReadAllText(strat));
                }
            var held = Hold(release);
            var letGo = System.Threading.Tasks.Task.Delay(200).ContinueWith(_ => held.Dispose());
            JournalFetch.Swap(release, published);
            Assert.Equal("new", File.ReadAllText(strat));
            Assert.False(Directory.Exists(published + ".old"));
            letGo.Wait();
        }
        finally
        {
            if (Directory.Exists(root)) JournalFetch.Delete(root);
        }
    }
}
