using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Control = GTA.Control;

namespace VClone
{
    public enum EntryChoice
    {
        None,
        KeyClone,
        SmashWindow
    }

    public sealed class EntryPromptMenu
    {
        private const float BadgeDrawSize = 64.8f;
        private const float TextOffsetX = 66f;
        private const float Row1TextOffsetY = 3.5f;
        private const float Row2TextOffsetY = 34.8f;
        private const float LabelScale = 0.40f;

        private static readonly Color LabelColor = Color.FromArgb(255, 244, 248, 244);

        private CustomSprite _keyboardBadges;
        private CustomSprite _gamepadBadges;
        private TextElement _cloneLabel;
        private TextElement _smashLabel;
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

            var size = new SizeF(BadgeDrawSize, BadgeDrawSize);
            _keyboardBadges = new CustomSprite(kbPath, size, PointF.Empty, Color.White);
            _gamepadBadges = new CustomSprite(padPath, size, PointF.Empty, Color.White);

            // chalet london = vanilla gta subtitle font
            _cloneLabel = new TextElement(
                "Clone Key",
                PointF.Empty,
                LabelScale,
                LabelColor,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left,
                shadow: true,
                outline: true
            );

            _smashLabel = new TextElement(
                "Smash Window",
                PointF.Empty,
                LabelScale,
                LabelColor,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left,
                shadow: true,
                outline: true
            );

            _assetsReady = true;
        }

        private void DrawAtDoorHandle(Vehicle vehicle, bool usingKeyboard)
        {
            PointF origin = ProjectHandleToCanvas(vehicle);

            CustomSprite badges = usingKeyboard ? _keyboardBadges : _gamepadBadges;
            badges.Position = origin;
            badges.ScaledDraw();

            _cloneLabel.Position = new PointF(origin.X + TextOffsetX, origin.Y + Row1TextOffsetY);
            _cloneLabel.ScaledDraw();

            _smashLabel.Position = new PointF(origin.X + TextOffsetX, origin.Y + Row2TextOffsetY);
            _smashLabel.ScaledDraw();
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

            x = Math.Max(24f, Math.Min(canvasW - 210f, x));
            y = Math.Max(36f, Math.Min(canvasH - BadgeDrawSize - 36f, y));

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
