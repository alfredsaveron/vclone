using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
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

        private CustomSprite _keyboardPrompt;
        private CustomSprite _gamepadPrompt;
        private bool _assetsReady;
        private int _inputCooldownUntil;

        public void SetCooldown(int durationMs)
        {
            _inputCooldownUntil = Game.GameTime + durationMs;
        }

        public EntryChoice UpdateAndDraw(Vehicle target)
        {
            if (target == null || !target.Exists())
                return EntryChoice.None;

            EnsureUiReady();

            bool usingKeyboard = Function.Call<bool>(Hash.IS_USING_KEYBOARD_AND_MOUSE, 0);
            SuppressDoorControls(usingKeyboard);
            DrawAtDoorHandle(target, usingKeyboard);

            if (Game.GameTime < _inputCooldownUntil)
                return EntryChoice.None;

            if (IsDisabledJustPressed(Control.Enter))
                return EntryChoice.KeyClone;

            Control smashControl = usingKeyboard ? Control.Context : Control.Jump;
            if (IsDisabledJustPressed(smashControl))
                return EntryChoice.SmashWindow;

            return EntryChoice.None;
        }

        private void EnsureUiReady()
        {
            if (_assetsReady)
                return;

            PromptAssetGenerator.EnsureAssets(out string kbPath, out string padPath);

            var size = new SizeF(SpriteDrawWidth, SpriteDrawHeight);
            _keyboardPrompt = new CustomSprite(kbPath, size, PointF.Empty, Color.White);
            _gamepadPrompt = new CustomSprite(padPath, size, PointF.Empty, Color.White);
            _assetsReady = true;
        }

        private void DrawAtDoorHandle(Vehicle vehicle, bool usingKeyboard)
        {
            PointF origin = ProjectHandleToCanvas(vehicle);
            CustomSprite sprite = usingKeyboard ? _keyboardPrompt : _gamepadPrompt;
            sprite.Position = origin;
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
