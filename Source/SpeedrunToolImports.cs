using System;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

[ModImportName("SpeedrunTool.SaveLoadControl")]
public static class SpeedrunToolImports
{
    public static Func<bool> SaveState;
}
