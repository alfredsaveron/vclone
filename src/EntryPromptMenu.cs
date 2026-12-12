using System;
using System.Drawing;
using System.Windows.Forms;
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
        BreakWindow,
        Cancelled
    }

    public sealed class EntryPromptMenu
    {
        private const float CardWidth = 220f;
        private const float CardHeight = 114f;
        private const float RowHeight = 25f;
        private const int InputDebounceMs = 120;

        private static readonly Color PanelBg = Color.FromArgb(220, 14, 16, 20);
        private static readonly Color AccentGreen = Color.FromArgb(245, 76, 175, 106);
        private static readonly Color ActiveRowBg = Color.FromArgb(210, 46, 108, 66);
        private static readonly Color IdleRowBg = Color.FromArgb(140, 28, 32, 38);
        private static readonly Color PrimaryText = Color.FromArgb(245, 245, 245, 245);
        private static readonly Color SubtleText = Color.FromArgb(190, 175, 182, 190);

        private int _selectedIndex;
        private int _openedAt;
        private string _headerTitle = string.Empty;
        private EntryChoice _pendingKeySelection;

        public bool IsOpen { get; private set; }
        public Vehicle TargetVehicle { get; private set; }

        public void Open(Vehicle vehicle)
        {
            TargetVehicle = vehicle;
            _headerTitle = VehicleFilter.GetReadableName(vehicle).ToUpperInvariant();
            _selectedIndex = 0;
            _openedAt = Game.GameTime;
            _pendingKeySelection = EntryChoice.None;
            IsOpen = true;
        }

        public void Close()
        {
            IsOpen = false;
            TargetVehicle = null;
            _pendingKeySelection = EntryChoice.None;
        }

        public void HandleKeyDown(Keys key)
        {
            if (!IsOpen)
                return;

            // small delay so pressing F to open doesn't immediately confirm option 1 on the same press
            bool canConfirm = Game.GameTime - _openedAt > InputDebounceMs;

            switch (key)
            {
                case Keys.Up:
                case Keys.W:
                case Keys.Down:
                case Keys.S:
                    ToggleRow();
                    break;

                case Keys.D1:
                case Keys.NumPad1:
                    if (canConfirm) _pendingKeySelection = EntryChoice.KeyClone;
                    break;

                case Keys.D2:
                case Keys.NumPad2:
                    if (canConfirm) _pendingKeySelection = EntryChoice.BreakWindow;
                    break;

                case Keys.Enter:
                case Keys.E:
                case Keys.F:
                    if (canConfirm) _pendingKeySelection = CurrentSelection();
                    break;

                case Keys.Back:
                    _pendingKeySelection = EntryChoice.Cancelled;
                    break;
            }
        }

        public EntryChoice Update()
        {
            if (!IsOpen)
                return EntryChoice.None;

            SuppressVanillaControls();

            if (_pendingKeySelection != EntryChoice.None)
            {
                EntryChoice picked = _pendingKeySelection;
                _pendingKeySelection = EntryChoice.None;
                return picked;
            }

            if (WasScrollOrDpadPressed())
                ToggleRow();

            if (IsDisabledJustPressed(Control.Aim) ||
                IsDisabledJustPressed(Control.PhoneCancel))
            {
                return EntryChoice.Cancelled;
            }

            if (Game.GameTime - _openedAt > InputDebounceMs && WasConfirmPressed())
                return CurrentSelection();

            return EntryChoice.None;
        }

        public void Draw()
        {
            if (!IsOpen || TargetVehicle == null || !TargetVehicle.Exists())
                return;

            PointF pos = ProjectNearDoor(TargetVehicle);

            new ContainerElement(pos, new SizeF(CardWidth, CardHeight), PanelBg).ScaledDraw();
            new ContainerElement(pos, new SizeF(CardWidth, 3f), AccentGreen).ScaledDraw();

            new TextElement(
                _headerTitle,
                new PointF(pos.X + 10f, pos.Y + 7f),
                0.30f,
                SubtleText,
                GTA.UI.Font.ChaletComprimeCologne,
                Alignment.Left
            ).ScaledDraw();

            DrawRow(pos.X + 8f, pos.Y + 30f, "[1]  Key Clone", _selectedIndex == 0);
            DrawRow(pos.X + 8f, pos.Y + 60f, "[2]  Break Window", _selectedIndex == 1);

            // TODO: add sound effects
            new TextElement(
                "Enter: Select   RMB: Cancel",
                new PointF(pos.X + 10f, pos.Y + 91f),
                0.24f,
                SubtleText,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left
            ).ScaledDraw();
        }

        private void ToggleRow()
        {
            _selectedIndex = _selectedIndex == 0 ? 1 : 0;
        }

        private EntryChoice CurrentSelection()
        {
            return _selectedIndex == 0 ? EntryChoice.KeyClone : EntryChoice.BreakWindow;
        }

        private static bool WasScrollOrDpadPressed()
        {
            return IsDisabledJustPressed(Control.WeaponWheelPrev)
                || IsDisabledJustPressed(Control.WeaponWheelNext)
                || IsDisabledJustPressed(Control.PhoneUp)
                || IsDisabledJustPressed(Control.PhoneDown);
        }

        private static bool WasConfirmPressed()
        {
            return IsDisabledJustPressed(Control.Enter)
                || IsDisabledJustPressed(Control.Context)
                || IsDisabledJustPressed(Control.PhoneSelect);
        }

        private static bool IsDisabledJustPressed(Control control)
        {
            return Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);
        }

        private static void DrawRow(float x, float y, string label, bool isSelected)
        {
            float rowWidth = CardWidth - 16f;
            Color bg = isSelected ? ActiveRowBg : IdleRowBg;

            new ContainerElement(new PointF(x, y), new SizeF(rowWidth, RowHeight), bg).ScaledDraw();

            if (isSelected)
                new ContainerElement(new PointF(x, y), new SizeF(3f, RowHeight), AccentGreen).ScaledDraw();

            new TextElement(
                label,
                new PointF(x + 10f, y + 3f),
                0.33f,
                isSelected ? PrimaryText : SubtleText,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left
            ).ScaledDraw();
        }

        private static PointF ProjectNearDoor(Vehicle vehicle)
        {
            Vector3 worldAnchor = VehicleFilter.GetDriverDoorWorldPos(vehicle) + new Vector3(0f, 0f, 0.35f);
            var outX = new OutputArgument();
            var outY = new OutputArgument();

            bool visible = Function.Call<bool>(
                Hash.GET_SCREEN_COORD_FROM_WORLD_COORD,
                worldAnchor.X,
                worldAnchor.Y,
                worldAnchor.Z,
                outX,
                outY
            );

            float canvasW = GTA.UI.Screen.ScaledWidth;
            float canvasH = GTA.UI.Screen.Height;

            float x = visible ? outX.GetResult<float>() * canvasW + 24f : canvasW * 0.60f;
            float y = visible ? outY.GetResult<float>() * canvasH - 55f : 310f;

            x = Math.Max(40f, Math.Min(canvasW - 250f, x));
            y = Math.Max(60f, Math.Min(canvasH - 150f, y));

            return new PointF(x, y);
        }

        private static void SuppressVanillaControls()
        {
            // up arrow pulls up franklin's hud phone if don't kill phone controls here
            Game.DisableControlThisFrame(Control.Phone);
            Game.DisableControlThisFrame(Control.PhoneUp);
            Game.DisableControlThisFrame(Control.PhoneDown);
            Game.DisableControlThisFrame(Control.PhoneSelect);
            Game.DisableControlThisFrame(Control.PhoneCancel);

            Game.DisableControlThisFrame(Control.Enter);
            Game.DisableControlThisFrame(Control.Context);
            Game.DisableControlThisFrame(Control.Attack);
            Game.DisableControlThisFrame(Control.Aim);
            Game.DisableControlThisFrame(Control.SelectWeapon);
            Game.DisableControlThisFrame(Control.WeaponWheelNext);
            Game.DisableControlThisFrame(Control.WeaponWheelPrev);
            Game.DisableControlThisFrame(Control.MeleeAttackLight);
            Game.DisableControlThisFrame(Control.MeleeAttackHeavy);
            Game.DisableControlThisFrame(Control.MeleeAttackAlternate);
        }
    }
}
