using System;
using System.Collections.Generic;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using VClone.Core;
using VClone.UI.Assets;
using VClone.Vehicles;
using Control = GTA.Control;

namespace VClone.UI
{
    public enum EntryChoice
    {
        None,
        KeyClone,
        SmashWindow
    }

    public sealed class EntryPromptMenu
    {
        private const float SpriteDrawWidth = 192f;
        private const float SpriteDrawHeight = 64.8f;

        private sealed class ThemeSprites
        {
            public CustomSprite Keyboard;
            public CustomSprite Gamepad;
        }

        private readonly Dictionary<PlayableCharacter, ThemeSprites> _spriteCache = new Dictionary<PlayableCharacter, ThemeSprites>();
        private int _inputCooldownUntil;

        public void SetCooldown(int durationMs)
        {
            _inputCooldownUntil = Game.GameTime + durationMs;
        }

        // pre-generate pngs at script startup so walking up to a car later never hitches
        public void Warmup()
        {
            GetSpritesFor(CharacterTheme.Franklin);
            GetSpritesFor(CharacterTheme.Michael);
            GetSpritesFor(CharacterTheme.Trevor);
        }

        public EntryChoice UpdateAndDraw(Vehicle target, CharacterTheme theme)
        {
            if (target == null || !target.Exists())
                return EntryChoice.None;

            ThemeSprites sprites = GetSpritesFor(theme);

            bool usingKeyboard = Function.Call<bool>(Hash.IS_USING_KEYBOARD_AND_MOUSE, 0);
            SuppressDoorControls(usingKeyboard);
            DrawAtDoorHandle(target, usingKeyboard ? sprites.Keyboard : sprites.Gamepad);

            if (Game.GameTime < _inputCooldownUntil)
                return EntryChoice.None;

            if (IsDisabledJustPressed(Control.Enter))
                return EntryChoice.KeyClone;

            Control smashControl = usingKeyboard ? Control.Context : Control.Jump;
            if (IsDisabledJustPressed(smashControl))
                return EntryChoice.SmashWindow;

            return EntryChoice.None;
        }

        private ThemeSprites GetSpritesFor(CharacterTheme theme)
        {
            if (_spriteCache.TryGetValue(theme.Character, out ThemeSprites cached))
                return cached;

            PromptAssetGenerator.EnsureAssets(theme, out string kbPath, out string padPath);

            var size = new SizeF(SpriteDrawWidth, SpriteDrawHeight);
            var created = new ThemeSprites
            {
                Keyboard = new CustomSprite(kbPath, size, PointF.Empty, Color.White),
                Gamepad = new CustomSprite(padPath, size, PointF.Empty, Color.White)
            };
            _spriteCache[theme.Character] = created;
            return created;
        }

        private static void DrawAtDoorHandle(Vehicle vehicle, CustomSprite sprite)
        {
            sprite.Position = ProjectHandleToCanvas(vehicle);
            sprite.ScaledDraw();
        }

        private static PointF ProjectHandleToCanvas(Vehicle vehicle)
        {
            Vector3 handleWorld = VehicleFilter.GetDriverDoorWorldPos(vehicle) + new Vector3(0f, 0f, 0.03f);
            var outX = new OutputArgument();
            var outY = new OutputArgument();

            bool onScreen = Function.Call<bool>(
                Hash.GET_SCREEN_COORD_FROM_WORLD_COORD,
                handleWorld.X,
                handleWorld.Y,
                handleWorld.Z,
                outX,
                outY
            );

            float canvasW = GTA.UI.Screen.ScaledWidth;
            float canvasH = GTA.UI.Screen.Height;

            // line up badge right on door handl
            float x = onScreen ? outX.GetResult<float>() * canvasW - 16f : canvasW * 0.54f;
            float y = onScreen ? outY.GetResult<float>() * canvasH - 22f : canvasH * 0.48f;

            x = Math.Max(24f, Math.Min(canvasW - SpriteDrawWidth - 24f, x));
            y = Math.Max(36f, Math.Min(canvasH - SpriteDrawHeight - 36f, y));

            return new PointF(x, y);
        }

        private static void SuppressDoorControls(bool usingKeyboard)
        {
            Game.DisableControlThisFrame(Control.Enter);

            if (usingKeyboard)
            {
                Game.DisableControlThisFrame(Control.Context);
            }
            else
            {
                Game.DisableControlThisFrame(Control.Jump);
            }
        }

        private static bool IsDisabledJustPressed(Control control)
        {
            return Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);
        }
    }
}
