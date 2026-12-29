using System.IO;

namespace Celeste.Mod.StratJournal;

public static class SafeFile
{
    /// Through a temporary file, so a crash can't leave half of one.
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }
}
