using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;
using MonoMod.RuntimeDetour;

namespace Celeste.Mod.StratJournal.InGame;

/// Watches a strat as a viewer would and checks what plays, then quits the game. It only runs when
/// STRATJOURNAL_CHECK names the file for its results and STRATJOURNAL_STRATS the strats
/// (InGame.csproj).
public class InGameCheck : EverestModule
{
    static readonly string Results = Environment.GetEnvironmentVariable("STRATJOURNAL_CHECK");
    static Hook input;
    // the running check, on top of the ones waiting for it
    static Stack<IEnumerator> script;
    public static readonly List<string> lines = new();
    static int failed;

    public override void Load()
    {
        if (string.IsNullOrEmpty(Results)) return;
        input = new Hook(typeof(RealInput).GetMethod(nameof(RealInput.Update)), Viewer.Update);
        On.Monocle.Engine.Update += Update;
    }

    public override void Unload()
    {
        input?.Dispose();
        On.Monocle.Engine.Update -= Update;
    }

    // this mod loads after the journal, so its hook runs after the journal's
    static void Update(On.Monocle.Engine.orig_Update orig, Engine self, GameTime time)
    {
        orig(self, time);
        if (script == null)
        {
            if (Engine.Scene is not Overworld { Current: OuiMainMenu or OuiTitleScreen }) return;
            script = new Stack<IEnumerator>(new[] { Checks.All() });
        }
        Watched.Update();
        try
        {
            while (script.TryPeek(out var step))
            {
                if (!step.MoveNext()) script.Pop();
                else if (step.Current is IEnumerator inner) script.Push(inner);
                else return;
            }
            lines.Add(failed == 0 ? "all passed" : $"{failed} failed");
        }
        catch (Exception e)
        {
            lines.Add($"FAIL {e}");
        }
        File.WriteAllLines(Results, lines);
        On.Monocle.Engine.Update -= Update;
        Engine.Instance.Exit();
    }

    public static void Note(bool ok, string what)
    {
        if (!ok) failed++;
        lines.Add($"{(ok ? "ok  " : "FAIL")} {what}");
        Logger.Info("InGameCheck", lines[^1]);
    }
}

/// The viewer's keyboard and mouse: what RealInput reads in place of the devices.
static class Viewer
{
    public static readonly HashSet<Keys> Held = new();
    /// Where the mouse is, in the HUD's 1920×1080, and its button.
    public static Vector2 Mouse;
    public static bool Click;
    /// A key held from the next frame drawn to the one after it.
    public static Keys? Tap;
    static bool tapping;

    public static void Drawn()
    {
        if (tapping) Tap = null;
        tapping = Tap != null;
    }

    /// How often the journal has read it.
    public static int Reads;

    static FieldInfo Field(string name) => typeof(RealInput).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
    static readonly FieldInfo keyboard = Field("keyboard"), lastKeyboard = Field("lastKeyboard"), mouse = Field("mouse"), lastMouse = Field("lastMouse");

    public static void Update(Action _)
    {
        Reads++;
        lastKeyboard.SetValue(null, keyboard.GetValue(null));
        lastMouse.SetValue(null, mouse.GetValue(null));
        keyboard.SetValue(null, new KeyboardState((tapping ? Held.Append(Tap.Value) : Held).ToArray()));
        // the way back from RealInput.MousePosition
        var at = Vector2.Transform(Mouse, Engine.ScreenMatrix);
        mouse.SetValue(null, new MouseState((int)MathF.Round(at.X) + Engine.Viewport.X, (int)MathF.Round(at.Y) + Engine.Viewport.Y, 0,
            Click ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
    }
}

/// What the journal says it's doing, by one name each here.
static class Journal
{
    public static bool Watching => StratJournalManager.Watching != null;
    public static bool Playing => StratJournalManager.Viewing is { Playing: true };
    public static bool AuthorTiming => StratJournalManager.Viewing is { AuthorTiming: true };
    public static bool Seeking => StratJournalManager.Viewing?.SeekingTo != null;
    public static bool Settling => StratJournalManager.Viewing is { Settling: true };
    public static bool Pausing => StratJournalManager.Viewing?.Pausing != null;
    public static int Speed => StratJournalManager.Viewing?.SpeedIndex ?? 0;
    public static int Played => TasBridge.Played;
    public static int Total => TasBridge.TotalFrames;
    /// On its way to a frame, or not started yet.
    public static bool Ready => Watching && !Seeking && !Settling && TasBridge.Running && !TasBridge.FastForwarding;
}

/// What played, an update at a time.
static class Watched
{
    /// Where Madeline is after each frame, from the first time it played.
    static readonly Dictionary<int, Vector2> first = new();
    /// Frames she was somewhere else later.
    public static readonly SortedSet<int> Moved = new();
    public static int Compared { get; private set; }
    /// The updates each frame has been on screen for, since Clear.
    public static readonly Dictionary<int, int> Updates = new();
    /// The frames that came on screen since Clear, in order.
    public static readonly List<int> Order = new();
    /// The speed each frame came on screen at.
    public static readonly Dictionary<int, float> Speeds = new();

    /// Another strat: her places are its own.
    public static void NewStrat() { first.Clear(); Clear(); }
    public static void Clear() { Updates.Clear(); Order.Clear(); Speeds.Clear(); }

    public static void Update()
    {
        if (!Journal.Watching || !TasBridge.Running || Journal.Seeking || TasBridge.FastForwarding || Engine.Scene is not Level level) return;
        int played = Journal.Played;
        if (Order.Count == 0 || Order[^1] != played) { Order.Add(played); Speeds[played] = TasBridge.PlaybackSpeed; }
        Updates[played] = Updates.GetValueOrDefault(played) + 1;
        if (StratJournalManager.Variation != null || level.Tracker.GetEntity<global::Celeste.Player>() is not { } madeline) return;
        if (first.TryAdd(played, madeline.ExactPosition)) return;
        Compared++;
        if (first[played] != madeline.ExactPosition) Moved.Add(played);
    }
}
