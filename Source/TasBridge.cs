using System;
using System.Collections.Generic;
using System.IO;
using MonoMod.ModInterop;
using TasManager = TAS.Manager;

namespace Celeste.Mod.StratJournal;

/// The only code that uses CelesteTAS's own classes, since it has no stable API to play a file or
/// read the current frame. Files are played the way QuickTools plays them.
public static class TasBridge
{
    static readonly List<TasComment> comments = new();
    static object lastFirstInput;
    static int lastInputCount = -1;

    public static bool Running => TasManager.Running;
    public static bool Paused => TasManager.CurrState == TasManager.State.Paused;
    /// Playing on by itself: not paused, nor stepping a frame.
    public static bool Playing => TasManager.CurrState == TasManager.State.Running;
    public static bool FastForwarding => TasManager.FastForwarding;
    /// Pauses or resumes from the next frame on, as the pause hotkey does.
    public static void Pause() => TasManager.NextState = TasManager.State.Paused;
    public static void Resume() => TasManager.NextState = TasManager.State.Running;
    /// Plays one frame and pauses, as the frame advance hotkey does.
    public static void Advance() => TasManager.NextState = TasManager.State.FrameAdvance;
    /// The frames played so far: the next one to play, as breakpoints and comments count frames.
    public static int Played => TasManager.Controller.CurrentFrameInTas;
    /// 1 at normal speed; a breakpoint's speed or CelesteTAS's slow and fast forward change it.
    public static float PlaybackSpeed => TasManager.PlaybackSpeed;
    /// The frame whose inputs were applied last, which is the one on screen; -1 before the first.
    public static int Frame => TasManager.Controller.CurrentFrameInTas - 1;
    public static int TotalFrames => TasManager.Controller.Inputs.Count;
    /// The file CelesteTAS plays (or last played).
    public static string FilePath => TasManager.Controller.FilePath;

    /// True once after each parse of CelesteTAS's file, and once after this mod is (re)loaded so a
    /// hot reload picks up the file CelesteTAS already has. Every parse makes new input objects, so
    /// comparing the first one is enough; CelesteTAS's [ParseFileEnd] list is gathered only at game
    /// start and would keep calling the old code after a reload.
    public static bool TakeParsed()
    {
        var inputs = TasManager.Controller.Inputs;
        object first = inputs.Count > 0 ? inputs[0] : null;
        if (inputs.Count == lastInputCount && ReferenceEquals(first, lastFirstInput)) return false;
        (lastInputCount, lastFirstInput) = (inputs.Count, first);
        Parses++;
        return true;
    }

    /// How many parses TakeParsed has seen, to tell a file read again from one not yet read.
    public static int Parses { get; private set; }

    /// CelesteTAS's current file: its comments (a list reused by the next call), its frame count,
    /// the frames of the input line that starts on a frame, and its files' lines (read once each,
    /// for Frame Checker directives; CelesteTAS keeps no line for a 0-frame input).
    public static IReadOnlyList<TasComment> Comments(out int frames, out Func<int, int> lineLength, out Func<string, IReadOnlyList<string>> fileLines)
    {
        var read = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        fileLines = file =>
        {
            if (read.TryGetValue(file, out var lines)) return lines;
            try { lines = File.ReadAllLines(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines = null; }
            return read[file] = lines;
        };
        var controller = TasManager.Controller;
        comments.Clear();
        foreach (var frame in controller.Comments)
            foreach (var c in frame.Value)
                comments.Add(new TasComment(frame.Key, c.FilePath, c.FileLine, c.Text));
        var inputs = controller.Inputs;
        frames = inputs.Count;
        lineLength = f => f >= 0 && f < inputs.Count ? inputs[f].Frames : 0;
        return comments;
    }

    /// Makes a file CelesteTAS's file and plays it from its start. It's read again even when it's
    /// already the file, since the playback file keeps its path while its content changes.
    public static void Play(string path)
    {
        string full = Path.GetFullPath(path);
        int play = ++playsAsked;
        TasManager.AddMainThreadAction(() =>
        {
            if (TasManager.Running) TasManager.DisableRun();
            TasManager.Controller.FilePath = full;
            TasManager.Controller.RefreshInputs(forceRefresh: true);
            TasManager.NextState = TasManager.State.Running;
            playsTaken = play;
        });
    }

    static int playsAsked, playsTaken;
    /// A Play CelesteTAS hasn't taken yet: until it does, Running is still the run before, which
    /// stops when it does.
    public static bool PlayPending => playsTaken != playsAsked;

    public static void Stop() => TasManager.AddMainThreadAction(() =>
    {
        if (TasManager.Running) TasManager.DisableRun();
    });

    /// Makes a file CelesteTAS's file again, unless something else (Studio opening a file) has
    /// replaced `from` since. CelesteTAS reads it when its file changes.
    public static void GiveBack(string file, string from) => TasManager.AddMainThreadAction(() =>
    {
        if (string.Equals(Path.GetFullPath(TasManager.Controller.FilePath), Path.GetFullPath(from), StringComparison.OrdinalIgnoreCase))
            TasManager.Controller.FilePath = file;
    });
}

/// CelesteTAS's stable API, for Studio popups.
[ModImportName("CelesteTAS")]
public static class TasApi
{
    public static Action<string, string, string> ShowStudioPopupMessage;
}
