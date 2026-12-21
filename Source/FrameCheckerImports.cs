using System;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

/// Frame Checker's exports: a CSV path is a full path or relative to the game folder.
[ModImportName("FrameChecker")]
public static class FrameCheckerImports
{
    public static Func<string, bool> ImportCSV;
    public static Action<bool> SetVisibility;
}
