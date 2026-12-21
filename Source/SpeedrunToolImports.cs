using System;
using MonoMod.ModInterop;

namespace Celeste.Mod.StratJournal;

/// SpeedrunTool's savestate controls (3.29.2 on): SaveState saves into the player's current slot
/// without a popup.
[ModImportName("SpeedrunTool.SaveLoadControl")]
public static class SpeedrunToolImports
{
    public static Func<bool> SaveState;
}
