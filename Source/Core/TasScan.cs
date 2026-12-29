using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Celeste.Mod.StratJournal;

public sealed class TasScan
{
    static readonly Regex LoadCommand = new(@"^(load|hard|rmx2)\d*$", RegexOptions.IgnoreCase);
    static readonly Regex RoomLabel = new(@"^lvl_([^\(\)]*)(?:\s\((\d+)\))?$");
    static readonly Regex SaveState = new(@"^\*\*\*!?[Ss]");

    public List<TasComment> Comments { get; } = new();
    public string[] Lines { get; private set; } = Array.Empty<string>();
    public Dictionary<int, int> LineLengths { get; } = new();
    public List<(int Frame, int Line, int Frames)> InputLines { get; } = new();
    public int TotalFrames { get; private set; }
    public List<string> Rooms { get; } = new();
    public string LoadArea { get; private set; }
    public int LoadSide { get; private set; }
    public string LoadRoom { get; private set; }
    public float? LoadX { get; private set; }
    public float? LoadY { get; private set; }
    public bool HasIncludes { get; private set; }
    public int? SaveStateFrame { get; private set; }

    public TasParse Parse => new(Comments, TotalFrames, LineLength, _ => Lines);

    public int LineLength(int frame) => LineLengths.GetValueOrDefault(frame);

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
        var args = TasArgs.Split(line.Substring(i), out _);
        if (args == null || args.Count < 2) return;
        var load = LoadCommand.Match(args[0]);
        if (!load.Success) return;
        LoadArea = TasArgs.Unquote(args[1]);
        LoadSide = load.Groups[1].Value.ToLowerInvariant() switch { "hard" => 1, "rmx2" => 2, _ => 0 };
        if (args.Count == 3) LoadRoom = RoomName(TasArgs.Unquote(args[2]));
        else if (args.Count >= 4 && Number(args[2], out float x) && Number(args[3], out float y)) (LoadX, LoadY) = (x, y);
    }

    public static string RoomName(string room) => room.StartsWith("lvl_") ? room.Substring(4) : room;

    static bool Number(string text, out float value) =>
        float.TryParse(TasArgs.Unquote(text), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
