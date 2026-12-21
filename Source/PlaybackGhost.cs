using System;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

/// Madeline as she was after a number of frames played: enough to draw her with the game's own
/// sprite and hair, as ClimbTrials' ghosts are.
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

/// Madeline's state on each frame of the strat being watched, recorded as it plays (fast-forwards
/// too), so dragging along the bar can show her at any frame at once while the real seek waits for
/// the release. Kept while the same strat, unchanged, and the same variation of it are watched again.
public static class GhostFrames
{
    static GhostFrame[] frames = Array.Empty<GhostFrame>();
    static string strat;
    static int lastPlayed = -1;

    /// The frames played when Madeline was first in control (-1 until seen): past her intro, no
    /// transition or cutscene.
    public static int FirstInControl { get; private set; } = -1;

    /// A strat plays, as written or as a variation: what was recorded of another goes, except its
    /// first `same` frames when they play the same.
    public static void Begin(JournalEntry entry, int? variation, int same = -1)
    {
        string key = $"{entry.Path}|{entry.Hash}|{variation}";
        if (key == strat) return;
        strat = key;
        if (same + 1 < frames.Length) Array.Clear(frames, same + 1, frames.Length - same - 1);
        lastPlayed = -1;
        if (FirstInControl > same) FirstInControl = -1;
    }

    /// Once a game update while watching.
    public static void Record()
    {
        // between a restart and CelesteTAS running again, the frame count isn't the screen's
        if (!TasBridge.Running) return;
        int played = TasBridge.Played, total = TasBridge.TotalFrames;
        if (played == lastPlayed || played < 0 || played > total) return;
        lastPlayed = played;
        // grows only when a longer strat is watched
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

    /// Madeline is in control on the frame on screen.
    public static bool InControl(Level level, Player player) =>
        !level.Transitioning && !level.InCutscene && !level.Paused && player.InControl && !player.Dead;

    /// The recorded state nearest at or before a frame (fast-forwarding can skip a few).
    public static bool TryGet(int played, out GhostFrame frame)
    {
        for (int i = Math.Min(played, frames.Length - 1); i >= 0 && i > played - 10; i--)
            if (frames[i].Has) { frame = frames[i]; return true; }
        frame = default;
        return false;
    }
}

/// The ghost drawn at the frame under the mouse while dragging along the bar. The room itself
/// stays as it is until the release seeks there.
public sealed class PlaybackGhost : Entity
{
    const float Alpha = 0.7f;
    const int HairSettleSteps = 10;
    PlayerSprite sprite;
    PlayerHair hair;
    int shown = -1;

    public PlaybackGhost()
    {
        Tag = Tags.Global | Tags.PauseUpdate | Tags.FrozenUpdate | Tags.TransitionUpdate;
        Depth = Depths.Player - 1;
    }

    // her sprite as she had it (with or without the backpack), made again when that changes
    void UseSprite(PlayerSpriteMode mode)
    {
        if (sprite != null && sprite.Mode == mode) return;
        if (sprite != null) { Remove(hair); Remove(sprite); }
        sprite = new PlayerSprite(mode) { Color = Color.White * Alpha };
        hair = new PlayerHair(sprite) { Alpha = Alpha };
        Add(hair);
        Add(sprite);
    }

    // drawn only while dragging, so it's set up as it's drawn (the level may be paused)
    public override void Update() { }

    public override void Render()
    {
        if (StratJournalManager.Watching == null || !PlaybackControls.Dragging) { shown = -1; return; }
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
            // the player turns her sprite only while drawing it, so the recorded scale faces right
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
