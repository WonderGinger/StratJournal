using System;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

[ModImportName("FrameChecker")]
public static class FrameCheckerImports
{
    public static Func<string, bool> ImportCSV;
    public static Action<bool> SetVisibility;
}
