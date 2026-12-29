namespace Celeste.Mod.StratJournal;

public struct KeyRepeat
{
    public const int Delay = 30, Every = 4;
    int held;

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
