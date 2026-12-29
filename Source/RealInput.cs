using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;
using SDL2;

namespace Celeste.Mod.StratJournal;

public static class RealInput
{
    static KeyboardState keyboard, lastKeyboard;
    static GamePadState pad, lastPad;
    static MouseState mouse, lastMouse;

    // Ctrl+B is another mod's hotkey, not B
    static readonly Keys[] Modifiers = { Keys.LeftControl, Keys.RightControl, Keys.LeftAlt, Keys.RightAlt, Keys.LeftShift, Keys.RightShift };

    public static void Update()
    {
        (lastKeyboard, lastPad, lastMouse) = (keyboard, pad, mouse);
        if (!Engine.Instance.IsActive || Engine.Commands.Open) (keyboard, pad, mouse) = (default, default, default);
        else (keyboard, pad, mouse) = (Keyboard.GetState(), GamePad.GetState((PlayerIndex)Input.Gamepad), Mouse());

        if (!TasBridge.Running) PadInUse = MInput.ControllerHasFocus;
        else if (pad.Buttons != lastPad.Buttons || pad.DPad != lastPad.DPad || pad.ThumbSticks.Left != lastPad.ThumbSticks.Left) PadInUse = true;
        else if (keyboard != lastKeyboard) PadInUse = false;
    }

    public static bool PadInUse { get; private set; }

    // CelesteTAS replaces Mouse.GetState while it plays, so this reads the mouse as FNA does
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
    public static bool Changed => keyboard != lastKeyboard || pad != lastPad;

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

    public static Vector2 MousePosition =>
        Vector2.Transform(new Vector2(mouse.X - Engine.Viewport.X, mouse.Y - Engine.Viewport.Y), Matrix.Invert(Engine.ScreenMatrix));

    public static bool MouseMoved => mouse.X != lastMouse.X || mouse.Y != lastMouse.Y;
    public static bool LeftPressed => mouse.LeftButton == ButtonState.Pressed && lastMouse.LeftButton == ButtonState.Released;
    public static bool LeftDown => mouse.LeftButton == ButtonState.Pressed;
}
