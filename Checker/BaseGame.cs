using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Celeste.Mod.StratJournal;

/// The base game's chapters, for checking a strat without the game: each side's checkpoints, as an
/// English game names them, and its rooms (base-game.json, written out of the game).
public sealed class BaseGame
{
    public sealed record Side(List<string> Checkpoints, List<string> Rooms);
    public sealed record Chapter(int Id, string Sid, List<Side> Sides);

    readonly List<Chapter> chapters;

    BaseGame(List<Chapter> chapters) => this.chapters = chapters;

    public static BaseGame Load()
    {
        using var json = typeof(BaseGame).Assembly.GetManifestResourceStream("base-game.json");
        return new BaseGame(JsonSerializer.Deserialize<List<Chapter>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    /// The chapter a console load names, by its number or SID, or null when it isn't the base game's.
    public Chapter Find(string area) => int.TryParse(area, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
        ? chapters.FirstOrDefault(c => c.Id == id) : chapters.FirstOrDefault(c => c.Sid == area);
}
