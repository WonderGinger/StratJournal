using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;
using SDL2;

namespace Celeste.Mod.StratJournal;

/// The player's own keyboard, pad and mouse, read once a game update. While a TAS plays, CelesteTAS
/// writes its inputs into the game's input state (MInput), so bindings checked the usual way would
/// see the TAS; CelesteTAS's own hotkeys read the devices the same way. Nothing here allocates.
public static class RealInput
{
    static KeyboardState keyboard, lastKeyboard;
    static GamePadState pad, lastPad;
    static MouseState mouse, lastMouse;

    // Ctrl+B (CelesteTAS's hitboxes) isn't B: a held modifier the binding doesn't name means
    // another mod's hotkey
    static readonly Keys[] Modifiers = { Keys.LeftControl, Keys.RightControl, Keys.LeftAlt, Keys.RightAlt, Keys.LeftShift, Keys.RightShift };

    public static void Update()
    {
        (lastKeyboard, lastPad, lastMouse) = (keyboard, pad, mouse);
        // nothing counts while the game isn't the focused window, or the console is open
        if (!Engine.Instance.IsActive || Engine.Commands.Open) (keyboard, pad, mouse) = (default, default, default);
        else (keyboard, pad, mouse) = (Keyboard.GetState(), GamePad.GetState((PlayerIndex)Input.Gamepad), Mouse());

        // the device the player last used, for the icons; the game's own idea (ControllerHasFocus)
        // is CelesteTAS's while it plays
        if (!TasBridge.Running) PadInUse = MInput.ControllerHasFocus;
        else if (pad.Buttons != lastPad.Buttons || pad.DPad != lastPad.DPad || pad.ThumbSticks.Left != lastPad.ThumbSticks.Left) PadInUse = true;
        else if (keyboard != lastKeyboard) PadInUse = false;
    }

    /// The player last used a controller, not the keyboard.
    public static bool PadInUse { get; private set; }

    // CelesteTAS makes Mouse.GetState() return its own mouse while it plays, so the mouse comes
    // from SDL (as FNA reads it), scaled from the window to the back buffer as FNA scales it
    static MouseState Mouse()
    {
        uint buttons = SDL.SDL_GetMouseState(out int x, out int y);
        var window = Engine.Instance.Window.ClientBounds;
        var buffer = Engine.Instance.GraphicsDevice.PresentationParameters;
        if (window.Width > 0 && window.Height > 0)
            (x, y) = (x * buffer.BackBufferWidth / window.Width, y * buffer.BackBufferHeight / window.Height);
        var left = (buttons & SDL.SDL_BUTTON_LMASK) != 0 ? ButtonState.Pressed : ButtonState.Released;
        return new MouseState(x, y, 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
    }

    public static bool Down(ButtonBinding binding) => binding != null && Down(binding, keyboard, pad);
    public static bool Pressed(ButtonBinding binding) => binding != null && Down(binding, keyboard, pad) && !Down(binding, lastKeyboard, lastPad);
    public static bool KeyPressed(Keys key) => keyboard.IsKeyDown(key) && !lastKeyboard.IsKeyDown(key);
    /// Whether a key or button changed since the last update.
    public static bool Changed => keyboard != lastKeyboard || pad != lastPad;

    /// Whether everything bound is held since this update: all the keys, or all the buttons, when
    /// there are at least `atLeast` of them.
    public static bool ComboPressed(ButtonBinding binding, int atLeast = 1) =>
        binding != null && ComboDown(binding, keyboard, pad, atLeast) && !ComboDown(binding, lastKeyboard, lastPad, atLeast);

    static bool ComboDown(ButtonBinding binding, KeyboardState keys, GamePadState buttons, int atLeast)
    {
        bool allKeys = binding.Keys.Count >= atLeast && !OtherModifierDown(keys, binding), allButtons = binding.Buttons.Count >= atLeast;
        foreach (var key in binding.Keys) allKeys &= keys.IsKeyDown(key);
        foreach (var button in binding.Buttons) allButtons &= buttons.IsButtonDown(button);
        return allKeys || allButtons;
    }

    static bool Down(ButtonBinding binding, KeyboardState keys, GamePadState buttons)
    {
        if (!OtherModifierDown(keys, binding))
            foreach (var key in binding.Keys)
                if (keys.IsKeyDown(key)) return true;
        foreach (var button in binding.Buttons)
            if (buttons.IsButtonDown(button)) return true;
        return false;
    }

    public static bool OtherModifierDown(KeyboardState keys, ButtonBinding binding)
    {
        foreach (var modifier in Modifiers)
            if (keys.IsKeyDown(modifier) && !binding.Keys.Contains(modifier)) return true;
        return false;
    }

    /// The mouse in the HUD's 1920×1080, as the game's own mouse position works it out.
    public static Vector2 MousePosition =>
        Vector2.Transform(new Vector2(mouse.X - Engine.Viewport.X, mouse.Y - Engine.Viewport.Y), Matrix.Invert(Engine.ScreenMatrix));

    public static bool MouseMoved => mouse.X != lastMouse.X || mouse.Y != lastMouse.Y;
    public static bool LeftPressed => mouse.LeftButton == ButtonState.Pressed && lastMouse.LeftButton == ButtonState.Released;
    public static bool LeftDown => mouse.LeftButton == ButtonState.Pressed;
}
