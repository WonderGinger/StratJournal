using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace Celeste.Mod.StratJournal;

public sealed class StratPreview
{
    const int LargestSize = 1280;
    static readonly string[] Names = { "preview.png", "preview.jpg", "preview.jpeg" };

    string path;
    Task<(string Path, int Width, int Height, byte[] Pixels)> loading;

    public Texture2D Texture { get; private set; }

    public void Show(string folder)
    {
        string wanted = folder == null ? null : Names.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
        if (wanted == path) return;
        path = wanted;
        Texture?.Dispose();
        Texture = null;
        loading = wanted == null ? null : Task.Run(() => Decode(wanted));
    }

    public void Update()
    {
        if (loading is not { IsCompleted: true }) return;
        var (loaded, width, height, pixels) = loading.Result;
        loading = null;
        if (loaded != path || pixels == null) return;
        Texture = new Texture2D(Engine.Graphics.GraphicsDevice, width, height);
        Texture.SetData(pixels);
    }

    static (string, int, int, byte[]) Decode(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Texture2D.TextureDataFromStreamEXT(stream, out int width, out int height, out byte[] pixels, LargestSize, LargestSize);
            return (path, width, height, pixels);
        }
        catch (Exception e)
        {
            Logger.Warn(StratJournalManager.Tag, $"Couldn't read {path}: {e.Message}");
            return (path, 0, 0, null);
        }
    }
}
