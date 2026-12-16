namespace Celeste.Mod.StratJournal;

/// A held key that fires on its press, then again after a delay and every few frames, as
/// ClimbTrials' replay frame step does (half a second, then every 4 frames).
public struct KeyRepeat
{
    public const int Delay = 30, Every = 4;
    int held;

    /// Called once a frame with whether the key is down; true when it fires.
    public bool Update(bool down)
    {
        if (!down) { held = 0; return false; }
        held++;
        if (held == 1) return true;
        int past = held - Delay - 1;
        return past >= 0 && past % Every == 0;
    }

    public bool Held => held > 0;
}
