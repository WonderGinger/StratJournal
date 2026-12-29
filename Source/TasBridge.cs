using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MonoMod.ModInterop;
using MonoMod.RuntimeDetour;
using TAS.Input;
using TAS.Module;
using TasManager = TAS.Manager;

namespace Celeste.Mod.StratJournal;

public static class TasBridge
{
    /// False when a CelesteTAS update changed something used here: then nothing plays, instead of failing mid-frame.
    public static bool Works { get; private set; }

    /// `eachFrame` runs after CelesteTAS has read its keys and before the game updates; `parsed` after each parse of its file.
    public static void Load(Action eachFrame, Action parsed)
    {
        Works = Compiles(typeof(CelesteTas));
        if (Works) CelesteTas.Load(eachFrame, parsed);
    }

    public static void Unload() { if (Works) CelesteTas.Unload(); }

    static bool Compiles(Type uses)
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in uses.GetNestedTypes(all).Append(uses))
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).Where(m => !m.ContainsGenericParameters))
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); }
                catch (Exception e) when (e is MissingMemberException or TypeLoadException)
                {
                    Logger.Warn(StratJournalManager.Tag, $"Watching is off: this CelesteTAS version doesn't have what {type.Name}.{method.Name} uses ({e.Message})");
                    return false;
                }
        return true;
    }

    /// Whether `eachFrame` runs: not with CelesteTAS switched off in its settings.
    public static bool RunsEachFrame => Works && CelesteTas.Enabled;
    public static bool Running => Works && CelesteTas.Running;
    public static bool Paused => Works && CelesteTas.Paused;
    /// Not paused, nor stepping a frame.
    public static bool Playing => Works && CelesteTas.Playing;
    public static bool FastForwarding => Works && CelesteTas.FastForwarding;
    public static float PlaybackSpeed => Works ? CelesteTas.PlaybackSpeed : 1f;
    /// Frames played so far, which is also the index of the next one.
    public static int Played => Works ? CelesteTas.Played : 0;
    /// The frame on screen.
    public static int Frame => Played - 1;
    public static int TotalFrames => Works ? CelesteTas.TotalFrames : 0;
    /// The file CelesteTAS plays, or last played.
    public static string FilePath { get => Works ? CelesteTas.FilePath : ""; set { if (Works) CelesteTas.FilePath = value; } }

    public static void Play(string path) { if (Works) CelesteTas.Play(path); }
    public static void Stop() { if (Works) CelesteTas.Stop(); }
    public static void Pause() { if (Works) CelesteTas.Pause(); }
    public static void Resume() { if (Works) CelesteTas.Resume(); }
    public static void Advance() { if (Works) CelesteTas.Advance(); }

    /// Good until the next parse.
    public static TasParse Parse() => Works ? CelesteTas.Parse() : new TasParse(Array.Empty<TasComment>(), 0, _ => 0, _ => null);

    static class CelesteTas
    {
        static Hook updateMeta, refreshInputs;
        static Action eachFrame, parsed;

        public static void Load(Action onFrame, Action onParse)
        {
            (eachFrame, parsed) = (onFrame, onParse);
            updateMeta = new Hook(() => TasManager.UpdateMeta(), UpdateMeta);
            refreshInputs = new Hook(() => TasManager.Controller.RefreshInputs(false), RefreshInputs);
        }

        public static void Unload()
        {
            updateMeta.Dispose();
            refreshInputs.Dispose();
        }

        static void UpdateMeta(Action orig)
        {
            orig();
            eachFrame();
        }

        static void RefreshInputs(Action<InputController, bool> orig, InputController self, bool force)
        {
            bool reads = force || self.NeedsReload;
            orig(self, force);
            if (reads) parsed();
        }

        public static bool Enabled => CelesteTasSettings.Instance.Enabled;
        public static bool Running => TasManager.Running;
        public static bool Paused => TasManager.CurrState == TasManager.State.Paused;
        public static bool Playing => TasManager.CurrState == TasManager.State.Running;
        public static bool FastForwarding => TasManager.FastForwarding;
        public static float PlaybackSpeed => TasManager.PlaybackSpeed;
        public static int Played => TasManager.Controller.CurrentFrameInTas;
        public static int TotalFrames => TasManager.Controller.Inputs.Count;
        public static string FilePath { get => TasManager.Controller.FilePath; set => TasManager.Controller.FilePath = value; }

        public static void Play(string path)
        {
            TasManager.DisableRun();
            TasManager.Controller.FilePath = path;
            TasManager.Controller.NeedsReload = true;
            TasManager.EnableRun();
        }

        public static void Stop() => TasManager.DisableRun();
        public static void Pause() => TasManager.NextState = TasManager.State.Paused;
        public static void Resume() => TasManager.NextState = TasManager.State.Running;
        public static void Advance() => TasManager.NextState = TasManager.State.FrameAdvance;

        public static TasParse Parse()
        {
            var controller = TasManager.Controller;
            var inputs = controller.Inputs;
            var comments = controller.Comments.SelectMany(frame => frame.Value, (frame, c) => new TasComment(frame.Key, c.FilePath, c.FileLine, c.Text)).ToList();
            var read = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            return new TasParse(comments, inputs.Count, f => f >= 0 && f < inputs.Count ? inputs[f].Frames : 0,
                file => read.TryGetValue(file, out var lines) ? lines : read[file] = Lines(file));
        }

        static string[] Lines(string file)
        {
            try { return File.ReadAllLines(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }
}

[ModImportName("CelesteTAS")]
public static class TasApi
{
    public static Action<string, string, string> ShowStudioPopupMessage;
}
