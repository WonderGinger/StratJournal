using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

/// A light read of one .tas file, for the journal and tests: comments with the frames CelesteTAS
/// would attach them to, input line lengths, room labels, and the first console load. It doesn't follow
/// Read, Repeat or Play; playback uses CelesteTAS's own parse.
public sealed class TasScan
{
    static readonly Regex LoadCommand = new(@"^(load|hard|rmx2)\d*$", RegexOptions.IgnoreCase);
    // CelesteTAS's room label, '#lvl_name' with an optional ' (2)' index
    static readonly Regex RoomLabel = new(@"^lvl_([^\(\)]*)(?:\s\((\d+)\))?$");
    // a savestate breakpoint: `***[!]S[speed]`
    static readonly Regex SaveState = new(@"^\*\*\*!?[Ss]");
    static readonly string[] FrameCheckerDirectives = { "range:", "until:", "fail:", "timeout:" };

    public List<TasComment> Comments { get; } = new();
    /// The file's lines.
    public string[] Lines { get; private set; } = Array.Empty<string>();
    /// Frame an input line starts on → its frames.
    public Dictionary<int, int> LineLengths { get; } = new();
    /// The input lines with frames, in order: the frame each starts on, its line (from 1) and frames.
    public List<(int Frame, int Line, int Frames)> InputLines { get; } = new();
    public int TotalFrames { get; private set; }
    /// The rooms named by room labels (#lvl_…), in file order without repeats.
    public List<string> Rooms { get; } = new();
    /// The first console load's chapter (an ID or SID), or null when there's none.
    public string LoadArea { get; private set; }
    /// Its side: 0 for load (A), 1 for hard (B), 2 for rmx2 (C).
    public int LoadSide { get; private set; }
    /// Its room, or null when it loads the chapter's start or a position.
    public string LoadRoom { get; private set; }
    /// Its position, when it loads one.
    public float? LoadX { get; private set; }
    public float? LoadY { get; private set; }
    /// Frame Checker directives (# range:, until:, fail:, timeout:).
    public int FrameCheckerLines { get; private set; }
    /// The file uses Read, Repeat or Play, so its frames here may differ from playback.
    public bool HasIncludes { get; private set; }
    /// The frame the file's first savestate breakpoint (`***S`) stops at, or null when it has none.
    public int? SaveStateFrame { get; private set; }

    /// This scan as a parse of its one file.
    public TasParse Parse => new(Comments, TotalFrames, LineLength, _ => Lines);

    public int LineLength(int frame) => LineLengths.GetValueOrDefault(frame);

    /// The frames played before this scan and another of the same strat (a variation) first differ.
    public int SameUntil(TasScan other)
    {
        for (int i = 0; i < InputLines.Count && i < other.InputLines.Count; i++)
            if (InputLines[i] != other.InputLines[i]) return Math.Min(InputLines[i].Frame, other.InputLines[i].Frame);
        return Math.Min(TotalFrames, other.TotalFrames);
    }

    public static TasScan Read(string path, string text)
    {
        var scan = new TasScan { Lines = text.Replace("\r\n", "\n").Split('\n') };
        using var reader = new StringReader(text);
        int number = 0;
        for (string raw = reader.ReadLine(); raw != null; raw = reader.ReadLine())
        {
            number++;
            string line = raw.Trim();
            if (line.StartsWith("***") && SaveState.IsMatch(line)) scan.SaveStateFrame ??= scan.TotalFrames;
            if (line.Length == 0 || line.StartsWith("***")) continue;
            if (line[0] == '#') { scan.Comment(path, number, line); continue; }
            if (char.IsLetter(line[0])) { scan.Command(line); continue; }
            if (InputLine.Parse(line) is { Frames: > 0 and var frames })
            {
                scan.LineLengths[scan.TotalFrames] = frames;
                scan.InputLines.Add((scan.TotalFrames, number, frames));
                scan.TotalFrames += frames;
            }
        }
        return scan;
    }

    void Comment(string path, int number, string line)
    {
        string text = line.Substring(1).Trim();
        Comments.Add(new TasComment(TotalFrames, path, number, text));
        if (Array.Exists(FrameCheckerDirectives, d => text.StartsWith(d, StringComparison.OrdinalIgnoreCase))) FrameCheckerLines++;
        // a label is '#' right before a letter, as in CelesteTAS
        var room = line.Length >= 2 && char.IsLetter(line[1]) ? RoomLabel.Match(text) : Match.Empty;
        if (room.Success && !Rooms.Contains(room.Groups[1].Value.Trim())) Rooms.Add(room.Groups[1].Value.Trim());
    }

    void Command(string line)
    {
        int i = 0;
        while (i < line.Length && char.IsLetterOrDigit(line[i])) i++;
        string name = line.Substring(0, i);
        if (name.Equals("Read", StringComparison.OrdinalIgnoreCase) || name.Equals("Repeat", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Play", StringComparison.OrdinalIgnoreCase))
        {
            HasIncludes = true;
            return;
        }
        if (LoadArea != null || !name.Equals("console", StringComparison.OrdinalIgnoreCase)) return;

        // console load|hard|rmx2 <ID or SID> [room | x y [speedX speedY]]
        var args = TasArgs.Split(line.Substring(i), out _, out _);
        if (args == null || args.Count < 2) return;
        var load = LoadCommand.Match(args[0]);
        if (!load.Success) return;
        LoadArea = TasArgs.Unquote(args[1]);
        LoadSide = load.Groups[1].Value.ToLowerInvariant() switch { "hard" => 1, "rmx2" => 2, _ => 0 };
        // a room may be written as its label, lvl_<room>
        if (args.Count == 3) LoadRoom = TasArgs.Unquote(args[2]) is var room && room.StartsWith("lvl_") ? room.Substring(4) : TasArgs.Unquote(args[2]);
        else if (args.Count >= 4 && Number(args[2], out float x) && Number(args[3], out float y)) (LoadX, LoadY) = (x, y);
    }

    static bool Number(string text, out float value) =>
        float.TryParse(TasArgs.Unquote(text), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
