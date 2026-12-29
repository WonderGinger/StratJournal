using Microsoft.Xna.Framework;
using Monocle;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

public static class StratJournalManager
{
    public const string Tag = "StratJournal";

    public static void Load()
    {
        JournalFetch.Recover(StratList.FetchedPath);
        TasBridge.Load(EachFrame, TasAnnotations.Rebuild);
        On.Monocle.Engine.Update += OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread += AnnotationLayers.AddTo;
        // listing the strats needs the chapters, which are loaded by then
        Everest.Events.GameLoader.OnLoadThread += StratFetch.StartIfEmpty;
    }

    public static void Initialize()
    {
        typeof(TasApi).ModInterop();
        typeof(FrameCheckerImports).ModInterop();
        typeof(SpeedrunToolImports).ModInterop();
        TasAnnotations.Rebuild();
    }

    public static void Unload()
    {
        StratWatch.StopWatching();
        TasBridge.Unload();
        On.Monocle.Engine.Update -= OnEngineUpdate;
        Everest.Events.LevelLoader.OnLoadingThread -= AnnotationLayers.AddTo;
        Everest.Events.GameLoader.OnLoadThread -= StratFetch.StartIfEmpty;
    }

    static void OnEngineUpdate(On.Monocle.Engine.orig_Update orig, Engine self, GameTime gameTime)
    {
        orig(self, gameTime);
        if (!TasBridge.RunsEachFrame) EachFrame();
        StratWatch.AfterUpdate();
    }

    static void EachFrame()
    {
        RealInput.Update();
        QuickMenu.Update();
        StratWatch.EachFrame();
    }
}
