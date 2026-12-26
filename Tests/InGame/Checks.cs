using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using static Celeste.Mod.StratJournal.InGame.InGameCheck;

namespace Celeste.Mod.StratJournal.InGame;

/// What a viewer does with real strats (the folder STRATJOURNAL_STRATS names, only read), and what
/// has to come of it. Each step goes on from where the one before left the game. A `yield return
/// null` waits for the next update.
static class Checks
{
    const Keys PlayPause = Keys.F13, Forward = Keys.F14, Back = Keys.F15, Faster = Keys.F16, Slower = Keys.F17, Restart = Keys.F18, Stop = Keys.F19, FromHere = Keys.F20;

    // the strat the viewer's controls are tried on
    static JournalEntry entry;
    static TasScan scan;
    static AnnotationTimeline timeline;
    // its frames: the author's ***S (CelesteTAS fast-forwards to it), the journal's savestate at
    // the first annotation, the first `# @Pause`, where the author's timing is over, and the last
    static int start, save, pause, calm, end;
    static int draws;

    static void Read(JournalEntry strat)
    {
        entry = strat;
        scan = TasScan.Read(strat.Path, File.ReadAllText(strat.Path));
        timeline = AnnotationTimeline.Build(scan.Parse);
        (start, save, end) = (scan.SaveStateFrame ?? 0, Seeking.SavePoint(scan).Frame, scan.TotalFrames);
        pause = timeline.Pauses.Count > 0 ? timeline.Pauses[0].Frame : end;
        calm = SpeedLines().Select(s => s.Frame).Concat(timeline.Pauses.Select(p => p.Frame)).DefaultIfEmpty(0).Max();
    }

    static IEnumerable<(int Frame, float Speed)> SpeedLines() =>
        from c in scan.Comments let speed = PlaybackFile.Speed("#" + c.Text) where speed != null select (c.Frame, speed.Value);

    /// The author's speed for the frame that `played` frames end on.
    static float SpeedAt(int played) => SpeedLines().Where(s => s.Frame < played).Select(s => s.Speed).DefaultIfEmpty(1f).Last();

    // one with everything the controls act on, and room between
    static bool HasEverything(JournalEntry strat)
    {
        if (strat.Durations == null) return false;
        Read(strat);
        return Seeking.CanSeek(scan) && start > 5 && save > start + 40 && pause > save + 20 && SpeedLines().Any() && end > calm + 60;
    }

    public static IEnumerator All()
    {
        On.Monocle.Engine.Draw += (orig, self, time) => { orig(self, time); draws++; };
        var s = StratJournalModule.Settings;
        foreach (var (binding, key) in new[] { (s.PlaybackPlayPause, PlayPause), (s.PlaybackStepForward, Forward), (s.PlaybackStepBack, Back), (s.PlaybackFaster, Faster),
            (s.PlaybackSlower, Slower), (s.PlaybackRestart, Restart), (s.PlaybackStop, Stop), (s.PlaybackPlayFromHere, FromHere) })
            (binding.Keys, binding.Buttons) = (new List<Keys> { key }, new List<Buttons>());

        var strats = JournalIndex.Load(Environment.GetEnvironmentVariable("STRATJOURNAL_STRATS")).Where(e => e.Listed && e.LoadsLevel).ToList();
        if (strats.FirstOrDefault(HasEverything) is not { } strat)
        {
            Note(false, $"none of the {strats.Count} strats has a ***S, # @Speed, # @Pause and variations, with frames between them");
            yield break;
        }
        Read(strat);
        lines.Add($"     {entry.Path}");
        yield return Updates(60);

        yield return FromTheMenu();
        yield return PlayAtTheEnd();
        yield return PausingAndStepping();
        yield return SlowerSpeeds();
        yield return PlayingOnAfterAStep();
        yield return Seeks();
        yield return SeeksThatPlayOn();
        yield return Restarts();
        yield return TheTimingToggle();
        yield return Variations();
        yield return Stopping();
        yield return PlayingFromHere();
        foreach (var other in strats.Where(e => e != strat)) yield return PlaysThrough(other);
        Note(Watched.Moved.Count == 0 && Watched.Compared > 1000, $"Madeline was in the same place on every frame, {Watched.Compared} compared; not on: {string.Join(", ", Watched.Moved.Take(20))}");
    }

    static IEnumerator FromTheMenu()
    {
        Note(StratJournalManager.Watch(entry), "a watch begins from the menu");
        yield return Until(() => Journal.Settling, "it settles on the level's first frame", 20);
        int at = Journal.Played;
        Watched.Clear();
        yield return Until(() => !Journal.Settling, "it plays on once the game is steady", 15);
        Note(at <= 2 && Journal.Played <= at + 2, $"nothing plays while it settles: from {at} to {Journal.Played}");
        yield return ToTheEnd(at + 1);
    }

    static IEnumerator PlaysThrough(JournalEntry strat)
    {
        Read(strat);
        lines.Add($"     {entry.Path}");
        StratJournalManager.StopWatching();
        yield return Updates(10);
        Watched.NewStrat();
        Note(StratJournalManager.Watch(entry), "a watch begins");
        yield return Until(() => Journal.Ready && Journal.Played > 0, "it plays", said: false);
        if (scan.HasIncludes) { yield return Until(() => TasBridge.Paused && Journal.Played >= Journal.Total, "it plays to the end", 60); yield break; }
        // the first frame can show before the fast-forward to the author's ***S
        yield return ToTheEnd(2);
    }

    // the author's timing, as CelesteTAS and the journal play it
    static IEnumerator ToTheEnd(int from)
    {
        yield return Until(() => Journal.Played >= end, "it plays to the end", 60);
        yield return Updates(20);
        int first = Watched.Order.First(f => f >= from);
        Note((start == 0 || first == start + 1) && InOrder(first, end), $"every frame plays, in order, from {first} to {Watched.Order[^1]}");
        foreach (var p in timeline.Pauses.Where(p => p.Frame > first))
            Note(Held(p), $"# @Pause, {p.Seconds} holds frame {p.Frame} for {Watched.Updates.GetValueOrDefault(p.Frame)} updates");
        var pauses = timeline.Pauses.Select(p => p.Frame).ToHashSet();
        var longer = Enumerable.Range(first + 1, end - first - 1).Where(f => !pauses.Contains(f) && Watched.Updates.GetValueOrDefault(f) != 1).ToList();
        Note(longer.Count == 0, $"the other frames are on screen for one update each {string.Join(" ", longer.Take(10))}");
        var off = Enumerable.Range(first + 1, end - first - 1).Where(f => Watched.Speeds.GetValueOrDefault(f) != SpeedAt(f)).ToList();
        Note(off.Count == 0, $"each at its # @Speed {string.Join(" ", off.Take(10).Select(f => $"{f}:{Watched.Speeds.GetValueOrDefault(f)}"))}");
        Note(Journal.Watching && TasBridge.Paused && !Journal.Playing && Journal.AuthorTiming, "it pauses at the end, still being watched");
    }

    static bool Held(Pause p) => Watched.Updates.GetValueOrDefault(p.Frame) - p.Seconds * 60 is >= 0 and <= 3;

    static IEnumerator PlayAtTheEnd()
    {
        Watched.Clear();
        yield return Press(PlayPause);
        yield return Until(() => Journal.Ready && Journal.Played > start && Journal.Played < end, "Play at the end plays again");
        int first = Watched.Order.First(f => f < end);
        Note(first == start || first == start + 1, $"from where the strat proper starts: {first}");
        Note(Journal.AuthorTiming, "at the author's timing");
    }

    static IEnumerator PausingAndStepping()
    {
        yield return Until(() => Journal.Played >= start + 15, $"it reaches {start + 15}");
        int at = Journal.Played + 1;
        yield return Press(PlayPause);
        yield return Arrived("pausing");
        Note(Journal.Played == at && TasBridge.Paused && !Journal.AuthorTiming, $"it's paused on the frame it was pressed on: {Journal.Played}, pressed on {at}");
        yield return Updates(20);
        Note(Journal.Played == at, "and stays there");

        yield return Press(Forward);
        yield return Updates(3);
        Note(Journal.Played == at + 1, $"a step forward is one frame: {Journal.Played - at}");
        // held: on the press, then after half a second every 4 updates
        Viewer.Held.Add(Forward);
        yield return Updates(KeyRepeat.Delay + 1 + 3 * KeyRepeat.Every);
        Viewer.Held.Clear();
        yield return Updates(5);
        Note(Journal.Played == at + 6, $"held, it repeats: {Journal.Played - at - 1} more");

        at = Journal.Played;
        for (int i = 0; i < 3; i++) { yield return Press(Back); yield return Updates(2); }
        yield return Until(() => Journal.Seeking, "stepping back seeks");
        yield return Arrived("stepping back");
        Note(Journal.Played == at - 3 && TasBridge.Paused, $"three steps back are one seek of three frames: {at - Journal.Played}");
    }

    static IEnumerator SlowerSpeeds()
    {
        yield return Press(PlayPause);
        for (int speed = 1; speed <= 3; speed++)
        {
            yield return Press(Slower);
            yield return Updates(3);
            int from = Journal.Played, each = 1 << speed;
            Watched.Clear();
            yield return Until(() => Journal.Played >= from + 2, "", said: false);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            yield return Until(() => Journal.Played >= from + 8, $"it plays at {PlaybackControls.SpeedNames[speed]}");
            double ms = clock.Elapsed.TotalMilliseconds / 6;
            Note(Journal.Speed == speed && Enumerable.Range(from + 2, 5).All(f => Watched.Updates.GetValueOrDefault(f) == each),
                $"{PlaybackControls.SpeedNames[speed]} shows each frame for {each} updates: {string.Join(" ", Enumerable.Range(from + 2, 5).Select(f => Watched.Updates.GetValueOrDefault(f)))} ({ms / (1000 / 60.0):0.0} by the clock)");
        }
        for (int i = 0; i < 3; i++) { yield return Press(Faster); yield return Updates(2); }
        Watched.Clear();
        yield return Until(() => Journal.Played >= calm + 10, "it plays at 1x again");
        Note(Journal.Speed == 0 && OnceEach(Watched.Order[0] + 2, calm + 8) && Watched.Speeds.Values.All(s => s == 1f), "at 1x without the author's pause or speeds");
        yield return Press(PlayPause);
        yield return Arrived("pausing at 1x");
    }

    // CelesteTAS pauses after a frame advance whatever it was asked since, so at each moment around one
    static IEnumerator PlayingOnAfterAStep()
    {
        const int Moments = 5;
        var stuck = new List<string>();
        for (int i = 0; i < 2 * Moments; i++)
        {
            bool slower = i < Moments;
            yield return ClickBar(start + 5);
            yield return Arrived("seeking");
            if (slower)
            {
                yield return Press(PlayPause);
                yield return Press(Slower);
                yield return Updates(4 + i);
                yield return Press(Faster);
            }
            else
            {
                Viewer.Held.Add(Forward);
                yield return Updates(1 + i - Moments);
                Viewer.Held.Add(PlayPause);
                yield return null;
                Viewer.Held.Clear();
            }
            int from = Journal.Played;
            yield return Updates(15);
            if (!Journal.Playing || Journal.Played < from + 12) stuck.Add($"{(slower ? "faster" : "play")} at moment {i % Moments}");
        }
        Note(stuck.Count == 0, $"it plays on after a step, whenever it's asked: {2 * Moments - stuck.Count} of {2 * Moments} {string.Join("; ", stuck)}");
        yield return Press(PlayPause);
        yield return Arrived("pausing");
    }

    static IEnumerator Seeks()
    {
        // before, at and after the journal's savestate, into a line and to its start, and the ends
        int[] targets = { start / 2, save, save + 1, calm + 5, pause, pause + 1, start, save - 1, end, start + 5, 1 };
        int landed = 0, played = 0, plays = 0;
        var wrong = new List<string>();
        for (int round = 0; round < 3; round++)
            foreach (int target in targets)
            {
                yield return ClickBar(target);
                yield return Arrived($"seeking to {target}");
                int at = Journal.Played;
                yield return Updates(5);
                if (at == target && Journal.Played == target && TasBridge.Paused) landed++;
                else wrong.Add($"{target} landed on {at}, then {Journal.Played}");
                if (target > end - 60) continue;
                // playing on right away: a fast-forward that isn't over would run to the end
                plays++;
                yield return Press(PlayPause);
                int until = draws + 10;
                while (draws < until) yield return null;
                if (Journal.Played > target && Journal.Played < target + 45 && !TasBridge.FastForwarding) played++;
                else wrong.Add($"played from {target} to {Journal.Played} in 10 drawn frames");
            }
        Note(landed == 3 * targets.Length, $"seeks land paused on their frame: {landed} of {3 * targets.Length}");
        Note(played == plays, $"and play on at normal speed: {played} of {plays} {string.Join("; ", wrong)}");

        yield return ClickBar(0);
        yield return Arrived("seeking to the start");
        Note(Journal.Played == 1 && TasBridge.Paused, $"a seek to the very start lands on the first frame: {Journal.Played}");
        yield return Press(Back);
        yield return Until(() => Journal.Seeking, "stepping back from it seeks", said: false);
        yield return Arrived("stepping back from it");
        Note(Journal.Played == 1 && TasBridge.Paused, $"and stepping back stays there: {Journal.Played}");

        // sought to a # @Pause's frame at the author's timing, it's past the pause
        yield return ClickBar(pause);
        yield return Arrived("seeking to the pause");
        yield return Click(Middle(PlaybackControls.Toggle));
        yield return Arrived("the author's timing");
        Watched.Clear();
        yield return Press(PlayPause);
        yield return Until(() => Journal.Played >= pause + 5, "it plays on from a # @Pause's frame");
        Note(Journal.AuthorTiming && Watched.Updates.GetValueOrDefault(pause) < 10, $"at the author's timing, without pausing there again: {Watched.Updates.GetValueOrDefault(pause)} updates");
    }

    // these resume by themselves as they arrive, inside CelesteTAS's fast-forward if it isn't over
    // yet: then the rest of the burst plays at once
    static IEnumerator SeeksThatPlayOn()
    {
        const int Times = 6;
        var ran = new List<string>();
        for (int i = 0; i < 2 * Times; i++)
        {
            bool atTheEnd = i % 2 == 0;
            // Play at the end goes back to the start; picking a speed plays the same frame again without the author's
            if (atTheEnd)
            {
                yield return ClickBar(end);
                yield return Arrived("seeking to the end");
            }
            else
            {
                yield return Press(Restart);
                yield return Until(() => Journal.Ready && Journal.Played >= start + 20 && Journal.Played < pause, "restarting", said: false);
            }
            int from = atTheEnd ? start : Journal.Played + 1;
            yield return Press(atTheEnd ? PlayPause : Faster);
            yield return Until(() => !Journal.Seeking, "arriving", said: false);
            int until = draws + 10;
            while (draws < until) yield return null;
            if (Journal.Played <= from || Journal.Played >= from + 45) ran.Add($"{from} to {Journal.Played}");
        }
        Note(ran.Count == 0, $"seeks that play on do it at normal speed: {2 * Times - ran.Count} of {2 * Times} {string.Join("; ", ran)}");
    }

    static IEnumerator Restarts()
    {
        for (int i = 0; i < 2; i++)
        {
            // the second time while a seek is on its way
            if (i == 1)
            {
                yield return ClickBar(end - 10);
                yield return Until(() => Journal.Seeking, "a seek begins");
            }
            string when = i == 0 ? "Restart" : "Restart during a seek";
            Watched.Clear();
            yield return Press(Restart);
            Watched.Clear();
            yield return Until(() => Journal.Ready && Journal.Played > start && Journal.Played < pause, $"{when} plays from the beginning");
            // from the journal's savestate it would be past the first annotation
            Note(Watched.Order.Count > 0 && Watched.Order[0] == start + 1 && Journal.AuthorTiming && Journal.Speed == 0, $"{when}: from frame {(Watched.Order.Count > 0 ? Watched.Order[0] : -1)}, at the author's timing");
            yield return Until(() => Journal.Played > pause, $"{when}: it reaches the pause");
            Note(InOrder(start + 1, pause) && Held(timeline.Pauses[0]), $"{when}: every frame, and the pause again: {Watched.Updates[pause]} updates");
        }
    }

    static IEnumerator TheTimingToggle()
    {
        yield return Press(PlayPause);
        yield return Arrived("pausing");
        yield return Updates(20);
        int at = Journal.Played;
        for (int i = 0; i < 2; i++)
        {
            bool author = !Journal.AuthorTiming;
            yield return Click(Middle(PlaybackControls.Toggle));
            yield return Arrived("the timing toggle");
            Note(Journal.AuthorTiming == author && Journal.Played == at && TasBridge.Paused, $"the toggle turns the author's timing {(author ? "on" : "off")}, on the same frame: {Journal.Played}, was {at}");
        }
    }

    static IEnumerator Variations()
    {
        var run = StratJournalManager.Variations;
        Note(run != null && Journal.Total == end, "the strat has variations");
        // another value of the first range, as a click on its box picks it
        var current = StratJournalManager.PlayingValues();
        int value = run.Trials.Select(t => t.Ends[0].Value).First(v => v != current[0]), trial = run.Pick(current, 0, value).Value, at = Journal.Played;
        Note(StratJournalManager.Pick(0, value), $"a variation is picked: trial {trial}, {value} in place of {current[0]}");
        yield return Arrived("the variation");
        int total = StratJournalManager.PlayingScan.TotalFrames;
        Note(StratJournalManager.Variation == trial && Journal.Played == at && TasBridge.Paused && Journal.Total == total, $"on the same frame, paused: {Journal.Played} of {Journal.Total}");
        yield return Press(Restart);
        yield return Until(() => Journal.Ready && Journal.Played > start && Journal.Played < pause, "Restart plays the variation");
        Note(StratJournalManager.Variation == trial && Journal.Total == total && StratJournalManager.PlayingValues()[0] == value, "and keeps it");
    }

    static IEnumerator Stopping()
    {
        Level left = null;
        StratJournalManager.StopWatching();
        yield return Updates(10);
        StratJournalManager.Watch(entry, level => left = level);
        bool settled = false;
        yield return Until(() => { settled |= Journal.Settling; return Journal.Ready && Journal.Played > start; }, "a watch begins from a level");
        Note(!settled && StratJournalManager.Variation == null && Journal.Total == end, "without settling, and without the last watch's variation");
        yield return Press(Stop);
        yield return Until(() => left != null, "Stop leaves as the watch asked");
        yield return Updates(5);
        Note(!Journal.Watching && !TasBridge.Running, "Stop ends the watch and the TAS");

        StratJournalManager.Watch(entry);
        yield return Until(() => Journal.Ready && Journal.Played > start, "another watch begins");
        TasBridge.Stop();
        yield return Until(() => !Journal.Watching, "stopping CelesteTAS ends the watch");
    }

    static IEnumerator PlayingFromHere()
    {
        yield return Updates(10);
        StratJournalManager.Watch(entry);
        yield return Until(() => Journal.Ready && Journal.Played >= start + 10, "a watch to play from");
        var madeline = Monocle.Engine.Scene.Tracker.GetEntity<global::Celeste.Player>();
        yield return Press(FromHere);
        yield return Until(() => !Journal.Watching && !TasBridge.Running, "Play From Here ends the watch");
        madeline = (Monocle.Engine.Scene as Level)?.Tracker.GetEntity<global::Celeste.Player>();
        Note(madeline is { Dead: false }, "and leaves Madeline in the level");
    }

    // ---- the viewer ------------------------------------------------------------------

    static IEnumerator Press(Keys key)
    {
        Viewer.Held.Add(key);
        yield return null;
        Viewer.Held.Remove(key);
        yield return null;
    }

    static IEnumerator Click(Vector2 at)
    {
        Viewer.Mouse = at;
        yield return Updates(2);
        Viewer.Click = true;
        yield return Updates(2);
        Viewer.Click = false;
        yield return null;
    }

    static Vector2 Middle(Rectangle box) => new(box.Center.X, box.Center.Y);

    static IEnumerator ClickBar(int frame)
    {
        var track = PlaybackControls.Track;
        return Click(new Vector2(track.Left + (float)track.Width * frame / Journal.Total, track.Center.Y));
    }

    static IEnumerator Updates(int count)
    {
        for (int i = 0; i < count; i++) yield return null;
    }

    static IEnumerator Arrived(string what) => Until(() => Journal.Ready && !TasBridge.FastForwarding, $"{what} arrives", said: false);

    static IEnumerator Until(Func<bool> done, string what, double seconds = 12, bool said = true)
    {
        var giveUp = DateTime.Now.AddSeconds(seconds);
        while (!done())
        {
            if (DateTime.Now > giveUp) { Note(false, $"{what}: not in {seconds} s (at {Journal.Played} of {Journal.Total}, watching {Journal.Watching}, running {TasBridge.Running}, paused {TasBridge.Paused}, seeking {Journal.Seeking})"); yield break; }
            yield return null;
        }
        if (said) Note(true, what);
    }

    static bool InOrder(int from, int to)
    {
        var order = Watched.Order.SkipWhile(f => f < from).TakeWhile(f => f <= to).ToList();
        return order.Count > 0 && order[^1] == to && order.Zip(order.Skip(1)).All(p => p.Second == p.First + 1);
    }

    static bool OnceEach(int from, int to) => Enumerable.Range(from, to - from + 1).All(f => Watched.Updates.GetValueOrDefault(f) == 1);
}
