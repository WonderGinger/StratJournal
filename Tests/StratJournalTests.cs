using System;
using System.Collections.Generic;
using System.IO;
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
        return AnnotationTimeline.Build(scan.Comments, scan.TotalFrames, scan.LineLength, _ => scan.Lines);
    }

    [Fact]
    public void CommaArgumentsAndOptions()
    {
        var l = Line("#@ Zone, 120, -40, 16, 16, label=\"land here\", until=end");
        Assert.Null(l.Error);
        Assert.Equal("Zone", l.Kind);
        Assert.Equal(new[] { "120", "-40", "16", "16" }, l.Args);
        Assert.Equal("land here", l.Options["LABEL"]);
        Assert.Equal("end", l.Options["until"]);
    }

    [Fact]
    public void SpacesSeparateWhenTheyComeFirstLikeCelesteTas()
    {
        var l = Line("#@ Zone 120 -40  16 16 for=30");
        Assert.Equal(new[] { "120", "-40", "16", "16" }, l.Args);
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

    [Theory]
    [InlineData("#@", "no kind")]
    [InlineData("#@ Text, \"open", "quote isn't closed")]
    [InlineData("#@ Text: hi", "comma or a space")]
    [InlineData("#@ Text, a, for=1, FOR=2", "given twice")]
    public void LineMistakes(string text, string error)
    {
        Assert.Contains(error, Line(text).Error);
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
    public void StudiosSpacedFormIsTheSameAnnotation()
    {
        var t = Timeline("   20", "# @ Text, a, for=line", "   12,R");
        Assert.Empty(t.Errors);
        Assert.Equal((20, 32), (t.Annotations.Single().Start, t.Annotations.Single().End));
    }

    [Fact]
    public void KindsCheckTheirArgumentsAndPlannedKindsWait()
    {
        var t = Timeline(
            "#@ Text",
            "#@ Marker, 1",
            "#@ Zone, 1, 2, 0, 4",
            "#@ Zone, 1, 2, 3, x",
            "#@ Text, hi, at=left",
            "#@ Text, hi, colour=red",
            "#@ Arrow, 1, 2",
            "#@ Text, hi, for=0",
            "#@ Text, hi, for=3, until=end",
            "#@ Prompt, R+J",
            "#@ Strat, \"A name\"",
            "   10");
        var messages = t.Errors.Select(e => e.Message).ToList();
        Assert.Equal(9, messages.Count);
        Assert.Contains("Text needs the text", messages[0]);
        Assert.Equal(1, t.Errors[0].Line);
        Assert.Contains("Marker needs x and y", messages[1]);
        Assert.Contains("width and height must be above 0", messages[2]);
        Assert.Contains("height \"x\" isn't a number", messages[3]);
        Assert.Contains("at=\"left\"", messages[4]);
        Assert.Contains("no option \"colour\"", messages[5]);
        Assert.Contains("no annotation kind \"Arrow\"", messages[6]);
        Assert.Contains("for=\"0\"", messages[7]);
        Assert.Contains("for or until, not both", messages[8]);
        Assert.Empty(t.Annotations);
    }

    [Fact]
    public void MistakesFoundWhenWorkingOutFrames()
    {
        var t = Timeline("#@ Text, a, until=Nowhere", "   10", "#@ Text, b");
        Assert.Equal(2, t.Errors.Count);
        Assert.Contains("no section or label \"Nowhere\"", t.Errors[0].Message);
        Assert.Contains("no input line below", t.Errors[1].Message);
        Assert.Equal(3, t.Errors[1].Line);
        Assert.Equal("strat.tas line 3: no input line below it to show on", t.Errors[1].ToString());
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
    public void ScanReadsLabelsRoomsStartAndFrameCheckerLines()
    {
        var scan = TasScan.Read("s.tas",
            "console hard 7 10512.69 -7400 75.8 0\n#lvl_a-00\n   10\n#Approach\n# range: 10..14\n   12,R\n## range: 1..2\n" +
            "#lvl_a-01 (2)\n#lvl_a-00\n# fail: Dead\n   5\n# Not a label\n#Exit\n   3");
        Assert.Equal(("7", 1), (scan.LoadArea, scan.LoadSide));
        Assert.Null(scan.LoadRoom);
        Assert.Equal((10512.69f, -7400f), (scan.LoadX.Value, scan.LoadY.Value));
        // only room labels count: '#lvl_' right after the '#'
        Assert.Equal(new[] { "a-00", "a-01" }, scan.Rooms);
        Assert.Equal(2, scan.FrameCheckerLines);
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
        Assert.Equal(new[] { new Section(0, "Approach", 2), new Section(5, "Exit", 6) }, t.Sections);
        Assert.Equal("Section needs a name", Assert.Single(t.Errors).Message);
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
        Assert.Equal(new[] { new Section(10, "Jump", 7) }, e.Sections);
        Assert.Equal(("7", 0, "a-02"), (e.Area, e.Side, e.Room));
        Assert.Null(e.StartX);
        Assert.Empty(e.Errors);
    }

    [Fact]
    public void EntryReadsItsHeaderAndErrors()
    {
        var e = JournalIndex.Parse(
            "console load 1 1\n#@ Strat, \"First jump\"\n#@ Tags, tech, cycle\n#@ Note, Works with 2 dashes\n#@ Tex, oops\n   10,R\n#@ Text, hi\n   5\n#lvl_1",
            "7a/jump.tas", "7a");
        Assert.Equal("First jump", e.Name);
        Assert.Equal(new[] { "tech", "cycle" }, e.Tags);
        Assert.Equal("Works with 2 dashes", e.Note);
        Assert.Equal(("1", "1"), (e.Area, e.Room));
        Assert.True(e.LoadsLevel);
        Assert.Equal(1, e.Annotations);
        var error = Assert.Single(e.Errors);
        Assert.StartsWith("line 5: no annotation kind \"Tex\"", error);
    }

    [Fact]
    public void NameDefaultsToTheFileName()
    {
        var e = JournalIndex.Parse("#@ Strat\n#lvl_a\n   5", "some/corner kick.tas");
        Assert.Equal("corner kick", e.Name);
        Assert.False(e.Named);
        Assert.Empty(e.Errors);
        Assert.False(e.LoadsLevel);
    }

    [Fact]
    public void FilesThatReadOthersSkipFrameChecks()
    {
        var e = JournalIndex.Parse("Read, setup, Start\n#@ Text, x, for=line\n#@ Text, y", "s.tas");
        Assert.Empty(e.Errors);
        Assert.Equal(2, e.Annotations);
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
            Assert.Equal(new[] { "b", "a", "Zed" }, entries.Select(e => e.Name));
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

    [Theory]
    [InlineData("7a 1500m yudrop - yujene", "1500 M", "yujene")]
    [InlineData("4a old trail blockless 1f jump half grav", "Old Trail", null)]
    [InlineData("8a arb hot and cold c-01", "Hot and Cold", null)]
    [InlineData("3a start 06-b extended demohyper", "Start", null)]
    [InlineData("5b pillarless - tiyo", null, "tiyo")]
    [InlineData("restart practice", null, null)]
    public void FileNamesSuggestACheckpointAndCredit(string name, string checkpoint, string credit)
    {
        string[] checkpoints = { "Start", "500 M", "1000 M", "1500 M", "Old Trail", "Hot and Cold", "Into the Core" };
        Assert.Equal(checkpoint, FileNameHints.Checkpoint(name, checkpoints));
        Assert.Equal(credit, FileNameHints.Credit(name));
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
        var a = JournalIndex.Parse("#@ Tags, cycle, tech\n#@ Category, ARB, Any%\n#@ Credit, someone\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a 1500m yudrop.tas");
        a.Chapter = "The Summit";
        a.CheckpointSuggestion = "1500 M";
        var b = JournalIndex.Parse("#@ Note, a door clip\n#@ Txt, x\nconsole load 5 b-02\n   5", "5a depths rcb - author.tas");
        b.Chapter = "Mirror Temple";
        b.CreditSuggestion = "author";
        var all = new[] { a, b };
        List<JournalEntry> Find(JournalQuery q) => JournalSearch.Find(all, q);

        Assert.Equal(new[] { a }, Find(new JournalQuery { Text = "yudrop 1500" }));
        Assert.Equal(new[] { b }, Find(new JournalQuery { Text = "DOOR" }));
        Assert.Empty(Find(new JournalQuery { Text = "yudrop door" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Chapter = "The Summit A" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Checkpoint = "1500 m" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Room = "a-01" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Category = "any%" }));
        Assert.Equal(new[] { a }, Find(new JournalQuery { Text = "TECH" }));
        Assert.Equal(new[] { b }, Find(new JournalQuery { Text = "author" }));
        Assert.Equal(all, Find(new JournalQuery()));
        Assert.Equal(new[] { "Any%", "ARB" }, JournalSearch.Values(all, JournalSearch.Categories));
    }

    [Fact]
    public void OnlyAStratLineListsAFile()
    {
        var draft = JournalIndex.Parse("#@ Tags, cycle\nconsole load 7 a-00\n   5", "7a draft.tas");
        var named = JournalIndex.Parse("#@ Strat, Yudrop\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a yudrop.tas");
        var unnamed = JournalIndex.Parse("#@ Strat\nconsole load 7 a-00\n#lvl_a-01\n   5", "7a unnamed.tas");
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
        var e = JournalIndex.Parse("#@ Strat\n" + body, "s.tas");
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
            var e = JournalIndex.Parse("#@ Strat" + text, "s.tas");
            (e.Chapter, e.Resolved, e.RoomCheckpoint) = (chapter, order, checkpoint);
            return e;
        }
        var late = Strat("\n#lvl_c-09\n   5", "Golden Ridge", 4, "Old Trail");
        var early = Strat("\n#lvl_c-02\n   5", "Golden Ridge", 4, "Old Trail");
        var sameRoom = Strat(", Named one\n#lvl_c-09\n   5", "Golden Ridge", 4, "Old Trail");
        var start = Strat("\n#lvl_a-00\n   5", "Golden Ridge", 4, "Start");
        var city = Strat("\n#lvl_1\n   5", "Forsaken City", 1, "Start");
        // the file's own checkpoint wins over the map's
        var named = Strat("\n#@ Checkpoint, Start\n#lvl_c-04\n   5", "Golden Ridge", 4, "Old Trail");
        var order = new Dictionary<string, int> { ["Start"] = 0, ["Old Trail"] = 2 };

        var book = JournalRooms.Group(new[] { late, early, sameRoom, start, city, named }, e => e.Resolved, e => order[JournalRooms.Checkpoint(e)]);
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
        });
        Assert.Equal(new[] { "Yudrop", "Any%, cycle", "a, b", "Strat 4", "blockless (1)", "blockless (2)" }, labels);
    }

    [Fact]
    public void BookPagesFollowChapterThenCheckpointOrder()
    {
        JournalEntry Strat(string name, string chapter, int order, int checkpoint)
        {
            var e = JournalIndex.Parse($"#@ Strat, {name}\n   5", name + ".tas");
            (e.Chapter, e.Resolved) = (chapter, order);
            e.CheckpointSuggestion = checkpoint.ToString();
            return e;
        }
        // Resolved stands in for the chapter's place in the game; the checkpoint for its order
        var summitLate = Strat("b", "The Summit", 7, 2);
        var summitEarly = Strat("z", "The Summit", 7, 1);
        var summitSame = Strat("a", "The Summit", 7, 2);
        var city = Strat("city", "Forsaken City", 1, 1);
        var noChapter = Strat("loose", null, 0, 0);
        var city2 = Strat("city2", "Forsaken City", 1, 0);
        var city3 = Strat("city3", "Forsaken City", 1, 3);

        var pages = JournalBook.Pages(new[] { summitLate, noChapter, summitEarly, city, summitSame, city2, city3 },
            e => e.Resolved, e => int.Parse(e.CheckpointSuggestion), perPage: 2, other: "Other");
        Assert.Equal(new[] { "Forsaken City A", "Forsaken City A (2)", "The Summit A", "The Summit A (2)", "Other" }, pages.Select(p => p.Title));
        Assert.Equal(new[] { city2, city }, pages[0].Strats);
        Assert.Equal(new[] { city3 }, pages[1].Strats);
        Assert.Equal(new[] { summitEarly, summitSame }, pages[2].Strats);
        Assert.Equal(new[] { summitLate }, pages[3].Strats);
        Assert.Equal(new[] { noChapter }, pages[4].Strats);

        var contents = JournalBook.Contents(pages);
        Assert.Equal(new[]
        {
            new ContentsLine("Forsaken City A", 0, 3),
            new ContentsLine("The Summit A", 2, 3),
            new ContentsLine("Other", 4, 1),
        }, contents);
    }

    [Fact]
    public void NearbyGroupsByRoomThenCheckpointThenChapter()
    {
        JournalEntry Strat(string text, string sid, string checkpoint, int side = 0)
        {
            var e = JournalIndex.Parse(text, "s.tas");
            (e.AreaSid, e.Side, e.CheckpointSuggestion) = (sid, side, checkpoint);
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
        Assert.True(JournalSearch.InRoom(otherSide, "Celeste/7-Summit", 1, "a-01"));
        Assert.False(JournalSearch.InRoom(otherSide, "Celeste/7-Summit", 0, "a-01"));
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
            Assert.Equal(new[] { new Section(0, "Jump", 2) }, second[0].Sections);

            // a touched but the same keeps what was worked out; b changed is read again; c is new
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(1));
            File.WriteAllText(b, "#@ Strat, Bee\n   5");
            File.WriteAllText(c, "   5");
            var third = JournalCache.Refresh(folders, JournalCache.Load(index, out _), out changed, out _);
            Assert.True(changed);
            Assert.Equal(new[] { "A", "Bee", "c" }, third.Select(e => e.Name));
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

    [Fact]
    public void PlaybackFileKeepsLinesBlanksBreakpointsAndFixesReads()
    {
        string folder = Path.Combine(Path.GetTempPath(), "strats");
        string[] strat = { "console load 4 1 2", "   1", "***S", "Read, setup, Start", "Read C:/abs/x", "#@ Section, Jump", "   5,R" };
        var file = PlaybackFile.Build(strat, folder, PlaybackPlan.FromStart(0));
        // the strat's breakpoint fast-forwards there, without its savestate; one at the end plays
        // on to the end
        Assert.Equal(strat.Length + 1, file.Lines.Count);
        Assert.Equal("***", file.Lines[2]);
        Assert.Equal("***0.5", PlaybackFile.Build(new[] { "***S0.5", "   5,R" }, folder, PlaybackPlan.FromStart(0)).Lines[0]);
        Assert.Equal("***1", file.Lines[^1]);
        Assert.Equal("***0.5", PlaybackFile.Build(new[] { "  ***!0.5", "   5,R" }, folder, PlaybackPlan.FromStart(0)).Lines[0]);
        // timing commands go, so the copy stays a draft that pauses at its end
        var timed = PlaybackFile.Build(new[] { "   5,R", "RealTime: 0:00.085(5)", "midwaychaptertime:", "#ChapterTime: x", "TimeTravel" }, folder, PlaybackPlan.FromStart(0));
        Assert.Equal(new[] { "   5,R", "", "", "#ChapterTime: x", "TimeTravel" }, timed.Lines);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, timed.StratLines);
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
        var file = PlaybackFile.Build(strat, "", Seeking.Plan(scan, 40));
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  36", "", "#@ Text, wall", "***S", "  3,R,Z", "***", "  10,R,Z", "", "#@ Section, Jump", "   2,R,J", "  10,R" }, file.Lines);
        Assert.Equal(6, file.StratLine(7));
        Assert.Equal(0, file.StratLine(8));
        Assert.Equal(6, file.StratLine(9));
        Assert.Equal(8, file.StratLine(11));

        // to the start of a line, and to the end
        Assert.Equal(new[] { "***", "   2,R,J" }, PlaybackFile.Build(strat, "", Seeking.Plan(scan, 50)).Lines.Skip(9).Take(2));
        Assert.Equal("***", PlaybackFile.Build(strat, "", Seeking.Plan(scan, 62)).Lines[^1]);

        // above the savestate, CelesteTAS mustn't load it, but keeps it for later
        var early = PlaybackFile.Build(strat, "", Seeking.Plan(scan, 10));
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  9", "***", "  27" }, early.Lines.Take(5));
        Assert.Contains("#***S", early.Lines);
        // at the savestate's own frame too: two breakpoints on one frame are one in CelesteTAS, and
        // a loaded state is already past its own
        var atSave = PlaybackFile.Build(strat, "", Seeking.Plan(scan, 37, authorSpeeds: true));
        Assert.Equal(new[] { "#***S1", "***!", "  13,R,Z" }, atSave.Lines.Skip(5).Take(3));

        // from the start: the savestate breakpoint carries the speed of the frames above it (not
        // the Speed line's just above it), so the setup isn't fast-forwarded or slowed
        var start = PlaybackFile.Build(strat, "", PlaybackPlan.FromStart(Seeking.SavePoint(scan).Line));
        Assert.Equal(new[] { "console load 4 1 2", "   1", "  36", "***1", "#@ Text, wall", "#***S1", "  13,R,Z", "***", "#@ Section, Jump", "   2,R,J", "  10,R", "***0.25" }, start.Lines);

        // with the author's timing kept: a forced stop at the target, their breakpoints only after it
        var timed = PlaybackFile.Build(strat, "", Seeking.Plan(scan, 40, authorSpeeds: true));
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

        Assert.Contains("seconds above 0", Timeline("#@ Pause", "   5,R").Errors.Single().Message);
        Assert.Contains("seconds above 0", Timeline("#@ Pause, 90", "   5,R").Errors.Single().Message);
        Assert.Contains("no options", Timeline("#@ Pause, 1, for=line", "   5,R").Errors.Single().Message);
        Assert.Contains("second pause", Timeline("#@ Pause, 1", "#@ Pause, 2", "   5,R").Errors.Single().Message);
        Assert.Contains("no input line below", Timeline("   5,R", "#@ Pause, 1").Errors.Single().Message);
        // the playback file leaves them be
        Assert.Equal("#@ Pause, 1", PlaybackFile.Build(new[] { "#@ Pause, 1", "   5,R" }, "", PlaybackPlan.FromStart(0)).Lines[0]);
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
        var lines = PlaybackFile.Build(strat, "", PlaybackPlan.FromStart(0)).Lines;
        Assert.Equal(new[] { "console load 4 1 2", "  36", "***1", "  13,R,Z", "***0.25", "#@ Section, Jump", "   2,R,J", "***1", "  10,R", "***0.5" }, lines);

        // without Speed lines nothing is added
        Assert.Equal(2, PlaybackFile.Build(new[] { "console load 4 1 2", "  36" }, "", PlaybackPlan.FromStart(0)).Lines.Count);

        // wrong ones are mistakes in the timeline and stay comments in the playback file
        Assert.Empty(Timeline("#@ Speed, 0.25", "   5,R").Errors);
        Assert.Contains("one number", Timeline("#@ Speed", "   5,R").Errors.Single().Message);
        Assert.Contains("below 5", Timeline("#@ Speed, 8", "   5,R").Errors.Single().Message);
        Assert.Contains("one number", Timeline("#@ Speed, 0.5, for=line", "   5,R").Errors.Single().Message);
        Assert.Equal("#@ Speed, slow", PlaybackFile.Build(new[] { "#@ Speed, slow", "   5,R" }, "", PlaybackPlan.FromStart(0)).Lines[0]);
    }

    [Fact]
    public void MarkedFrameCheckerLinesBecomeCaptionsForTheLineBelow()
    {
        var t = Timeline(
            "console load 4 1 2", "   1", "  36", "***", "   4,R,Z",
            "#@ Check", "# range: 10..12", "  12,R",
            "# range: 0..4", "#@ Check, caption", "   0,R,D",
            "#@ Check, caption, \"hold left until the corner\"", "# until: X < 4177", "# timeout: 16", "  32,L",
            "# range: 3..5", "   4,L",                        // not marked: hidden
            "#@ Check", "# range: -10..10", "Invoke Player.MoveH 0",
            "#@ Check", "## range: 1..2", "# fail: Y > -1140", "   6,L",
            "#@ Check", "   9,R");                           // no Frame Checker line: a mistake
        Assert.Equal(new[]
        {
            ("tries 10-12f", 41, 71),
            ("tries 0-4f", 53, 83),
            ("hold left until the corner", 53, 85),
            ("tries -10..10", 89, 119),
            ("fails if Y > -1140", 89, 119),
        }, t.Annotations.Select(a => (a.Text, a.Start, a.End)));
        Assert.All(t.Annotations, a => Assert.IsType<FrameCheckerKind>(a.Kind));
        var error = Assert.Single(t.Errors);
        Assert.Equal(25, error.Line);
        Assert.Contains("no Frame Checker line", error.Message);

        Assert.Contains("not \"line\"", Timeline("#@ Check, line", "# range: 1..2", "   2,R").Errors.Single().Message);
        Assert.Empty(Timeline("# range: 1..2", "   2,R").Annotations);
    }

    // a Frame Checker export like the ones it writes: two blocks per trial, the last one the end
    static string Export(int start, int end, string keys, params int[] values) =>
        "# FrameChecker Export\n# AreaSID=Celeste/4-GoldenRidge\n# AreaMode=0\n# NumColumns=1\n"
        + "TrialID,VariableIndex,StartValue,EndValue,Value,InputString,X,Y,SpeedX,SpeedY,State,Frames\n"
        + string.Concat(values.Select((v, trial) =>
            $"{trial},0,{start},{end},{v},\"{keys}\",8300.5,-3460,90,0,0,{70 + v}\n{trial},1,0,0,0,,8420,-3470,90,-40,0,{100 + v}\n"));

    static readonly string[] Strat = { "console load 4 8196 -3460", "   1", "  36", "#@ Check", "# range: 13..14", "  13,R,Z", "## range: 1..2", "  20,R", "# until: WallR", "  17,R" };

    [Fact]
    public void FrameCheckerExportsAreReadAndMatchedToTheStrat()
    {
        var run = FrameCheckerRun.Parse(Export(13, 14, "R,Z", 13, 14), out string error);
        Assert.Null(error);
        Assert.Equal(("Celeste/4-GoldenRidge", 0, 1, 2), (run.AreaSid, run.AreaMode, run.Columns, run.Trials));
        Assert.Equal(new[] { (13, 14, "R,Z") }, run.Ranges());
        Assert.Equal(new TrialBlock(1, 0, 13, 14, 14, "R,Z", 8300.5f, -3460, 90, 0, 0, 84), run.Blocks[2]);

        var ranges = FrameCheckerRun.RangesIn(Strat);
        Assert.Equal(new[] { new TasRange(13, 14, "R,Z", 5) }, ranges);
        Assert.Null(run.Mismatch(ranges));
        Assert.Contains("range 1 is 12..14", FrameCheckerRun.Parse(Export(12, 14, "R,Z", 13), out _).Mismatch(ranges));
        Assert.Contains("on \"R,J\"", FrameCheckerRun.Parse(Export(13, 14, "R,J", 13), out _).Mismatch(ranges));
        Assert.Contains("varied 1 lines, the strat has 0", run.Mismatch(new List<TasRange>()));
        Assert.Null(FrameCheckerRun.Parse("TrialID,X\n0,1", out error));
        Assert.Equal("not a Frame Checker export", error);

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
            Assert.Equal(csv, e.Results);
            Assert.Equal(2, e.ResultsTrials);
            Assert.Null(e.ResultsProblem);

            // a new experiment.csv is noticed without the strat changing, and one that doesn't fit says why
            var cache = entries.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(csv, Export(10, 12, "R", 11));
            var again = JournalCache.Refresh(new[] { (root, "") }, cache, out bool changed, out _);
            Assert.True(changed);
            Assert.Null(again[0].Results);
            Assert.Equal("experiment.csv doesn't fit: range 1 is 10..12 there, 13..14 in the strat", again[0].ResultsProblem);

            // one strat per folder: with two, the csv belongs to neither
            File.WriteAllText(csv, Export(13, 14, "R,Z", 13));
            File.WriteAllLines(Path.Combine(folder, "variant.tas"), Strat);
            Assert.Contains("more than one strat", JournalIndex.Read(strat, "").ResultsProblem);
        }
        finally
        {
            Directory.Delete(root, true);
        }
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
        "#@ Check, window", "# range: 13..14", "  13,R,Z",
        "#@ Check, window, \"2f window\"", "# range: 1..3", "   1,R,D",
        "  10,R",
    };

    static AnnotationTimeline WindowTimeline(string csv, params string[] lines)
    {
        var scan = TasScan.Read("strat.tas", string.Join("\n", lines));
        var run = csv == null ? null : FrameCheckerRun.Parse(csv, out _);
        return AnnotationTimeline.Build(scan.Comments, scan.TotalFrames, scan.LineLength, _ => scan.Lines, _ => run);
    }

    [Fact]
    public void WindowsShowWhereEachValueEndsAndWhichWork()
    {
        // the strat plays 13 and 1; 14 only worked with 2, and 3 was never written
        var t = WindowTimeline(TwoRangeExport((13, 1), (14, 2), (13, 2)), WindowStrat);
        Assert.Empty(t.Errors);
        Assert.False(t.WindowWithoutResults);
        var (rz, rd) = (t.Annotations[0], t.Annotations[1]);
        // above the window: only the check's own words
        Assert.Equal("", rz.Text);
        Assert.Equal((13, 14, 13), (rz.Window.Start, rz.Window.End, rz.Window.Own));
        Assert.Equal(new[] { WindowState.Works, WindowState.WithOtherInputs }, rz.Window.States);
        Assert.Equal("2f window", rd.Text);
        Assert.Equal(new[] { WindowState.Works, WindowState.Works, WindowState.NotInResults }, rd.Window.States);
        Assert.Equal("1-2", rd.Window.Works());
        // where each value ends its line, with the strat's values before it
        Assert.Equal(new (float, float)?[] { (8229, -3463), (8230, -3463) }, rz.Window.Ends);
        Assert.Equal(new (float, float)?[] { (8354, -3415), (8355, -3415), null }, rd.Window.Ends);
        Assert.Equal((37, 67), (rz.Start, rz.End));

        // without results: captions, and the journal is told
        var bare = WindowTimeline(null, WindowStrat);
        Assert.Empty(bare.Errors);
        Assert.True(bare.WindowWithoutResults);
        Assert.Equal("tries 13-14f", bare.Annotations[0].Text);
        Assert.Null(bare.Annotations[0].Window);

        // results for other ranges, and a window without a range
        Assert.Contains("don't fit: it varied 1 lines, the strat has 2", WindowTimeline(Export(13, 14, "R,Z", 13), WindowStrat).Errors[0].Message);
        Assert.Contains("window needs a # range:", WindowTimeline(null, "#@ Check, window", "# until: WallR", "   5,R").Errors.Single().Message);
    }

    [Fact]
    public void AWindowWithoutAnExportIsAMistakeOnTheStratsPage()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wm-journal-" + Guid.NewGuid().ToString("N")), strat = Path.Combine(folder, "strat.tas");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllLines(strat, WindowStrat);
            Assert.Contains(JournalIndex.Read(strat, "").Errors, e => e.Contains("Check, window draws from the Frame Checker results"));
            File.WriteAllText(Path.Combine(folder, "experiment.csv"), TwoRangeExport((13, 1)));
            var e = JournalIndex.Read(strat, "");
            Assert.Empty(e.Errors);
            Assert.NotNull(e.Results);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}