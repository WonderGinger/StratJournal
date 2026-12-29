using System;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

public struct GhostFrame
{
    public bool Has;
    public Vector2 Position;
    public string Animation;
    public int AnimationFrame;
    public Vector2 Scale;
    public Facings Facing;
    public PlayerSpriteMode Mode;
    public Color HairColor;
    public int HairCount;
}

public static class GhostFrames
{
    static GhostFrame[] frames = Array.Empty<GhostFrame>();
    static string strat;
    static int lastPlayed = -1;

    public static int FirstInControl { get; private set; } = -1;

    public static void Begin(JournalEntry entry, int? variation, int sameUntil = -1)
    {
        string key = $"{entry.Path}|{entry.Hash}|{variation}";
        if (key == strat) return;
        strat = key;
        if (sameUntil + 1 < frames.Length) Array.Clear(frames, sameUntil + 1, frames.Length - sameUntil - 1);
        lastPlayed = -1;
        if (FirstInControl > sameUntil) FirstInControl = -1;
    }

    public static void Record()
    {
        if (!TasBridge.Running) return;
        int played = TasBridge.Played, total = TasBridge.TotalFrames;
        if (played == lastPlayed || played < 0 || played > total) return;
        lastPlayed = played;
        if (frames.Length < total + 1) Array.Resize(ref frames, total + 1);
        if (Engine.Scene is not Level level || level.Tracker.GetEntity<Player>() is not Player player)
        {
            frames[played].Has = false;
            return;
        }
        if ((FirstInControl < 0 || played < FirstInControl) && InControl(level, player)) FirstInControl = played;
        frames[played] = new GhostFrame
        {
            Has = true, Position = player.Position, Animation = player.Sprite.CurrentAnimationID,
            AnimationFrame = player.Sprite.CurrentAnimationFrame, Scale = player.Sprite.Scale, Facing = player.Facing,
            Mode = player.Sprite.Mode, HairColor = player.Hair.Color, HairCount = player.Sprite.HairCount,
        };
    }

    public static bool InControl(Level level, Player player) =>
        !level.Transitioning && !level.InCutscene && !level.Paused && player.InControl && !player.Dead;

    public static bool TryGet(int played, out GhostFrame frame)
    {
        for (int i = Math.Min(played, frames.Length - 1); i >= 0 && i > played - 10; i--)
            if (frames[i].Has) { frame = frames[i]; return true; }
        frame = default;
        return false;
    }
}

public sealed class PlaybackGhost : Entity
{
    const float Alpha = 0.7f;
    const int HairSettleSteps = 10;
    PlayerSprite sprite;
    PlayerHair hair;
    int shown = -1;

    public PlaybackGhost()
    {
        Tag = AnnotationLayers.OnEveryFrame;
        Depth = Depths.Player - 1;
    }

    void UseSprite(PlayerSpriteMode mode)
    {
        if (sprite != null && sprite.Mode == mode) return;
        if (sprite != null) { Remove(hair); Remove(sprite); }
        sprite = new PlayerSprite(mode) { Color = Color.White * Alpha };
        hair = new PlayerHair(sprite) { Alpha = Alpha };
        Add(hair);
        Add(sprite);
    }

    // set up in Render instead, as the level may be paused
    public override void Update() { }

    public override void Render()
    {
        if (StratWatch.Watching == null || !PlaybackControls.Dragging) { shown = -1; return; }
        int at = PlaybackControls.DragFrame;
        if (!GhostFrames.TryGet(at, out var frame)) return;
        if (at != shown)
        {
            shown = at;
            Position = frame.Position;
            UseSprite(frame.Mode);
            if (frame.Animation != null && sprite.Has(frame.Animation))
            {
                if (sprite.CurrentAnimationID != frame.Animation) sprite.Play(frame.Animation);
                sprite.SetAnimationFrame(frame.AnimationFrame);
            }
            // the player turns her sprite only while drawing it
            sprite.Scale = new Vector2(Math.Abs(frame.Scale.X) * (int)frame.Facing, frame.Scale.Y);
            sprite.HairCount = frame.HairCount;
            hair.Color = frame.HairColor;
            hair.Facing = frame.Facing;
            hair.Start();
            for (int i = 0; i < HairSettleSteps; i++) hair.AfterUpdate();
        }
        base.Render();
    }
}
