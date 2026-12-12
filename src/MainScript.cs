using System;
using System.Collections.Generic;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace VClone
{
    public sealed class MainScript : Script
    {
        private const float DoorTriggerRange = 2.35f;
        private const float MenuCancelRange = 3.25f;
        private const int TargetScanIntervalMs = 120;
        private const int HandleCleanupIntervalMs = 10000;
        private const int BreakTaskGraceMs = 1500;

        private readonly EntryPromptMenu _entryMenu = new EntryPromptMenu();
        private readonly HashSet<int> _clonedVehicles = new HashSet<int>();

        private Vehicle _nearbyTarget;
        private int _nextTargetScanAt;
        private int _breakInTargetHandle = -1;
        private int _breakInGraceUntil;
        private int _nextCleanupAt;

        public MainScript()
        {
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += OnAborted;
        }

        private void OnTick(object sender, EventArgs e)
        {
            FlushDespawnedVehicles();

            Ped player = Game.Player.Character;
            if (!CanRunInteraction(player))
            {
                ResetInteractionState();
                return;
            }

            TrackOngoingBreakIn(player);

            if (_entryMenu.IsOpen)
            {
                TickEntryMenu(player);
                return;
            }

            if (TryCatchDistantEntryAttempt(player))
                return;

            if (Game.GameTime >= _nextTargetScanAt)
            {
                _nextTargetScanAt = Game.GameTime + TargetScanIntervalMs;
                _nearbyTarget = VehicleFilter.FindClosestTarget(player, DoorTriggerRange, _clonedVehicles);
            }

            if (_nearbyTarget == null || !_nearbyTarget.Exists() || _nearbyTarget.Handle == _breakInTargetHandle)
                return;

            if (Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(_nearbyTarget)) > DoorTriggerRange)
            {
                _nearbyTarget = null;
                return;
            }

            Game.DisableControlThisFrame(Control.Enter);
            DrawHelpText("Press ~INPUT_ENTER~ for entry options.");

            if (Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)Control.Enter))
            {
                player.Task.ClearAll();
                _entryMenu.Open(_nearbyTarget);
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (_entryMenu.IsOpen)
                _entryMenu.HandleKeyDown(e.KeyCode);
        }

        private void OnAborted(object sender, EventArgs e)
        {
            _entryMenu.Close();
        }

        private static bool CanRunInteraction(Ped player)
        {
            return VehicleFilter.IsFranklin(player)
                && !player.IsInVehicle()
                && !player.IsRagdoll;
        }

        private void ResetInteractionState()
        {
            if (_entryMenu.IsOpen)
                _entryMenu.Close();

            _nearbyTarget = null;
            _breakInTargetHandle = -1;
        }

        private void TickEntryMenu(Ped player)
        {
            Vehicle target = _entryMenu.TargetVehicle;
            if (!VehicleFilter.CanTargetForEntry(target, _clonedVehicles) || IsTooFarFromDoor(player, target))
            {
                _entryMenu.Close();
                return;
            }

            EntryChoice choice = _entryMenu.Update();
            _entryMenu.Draw();

            switch (choice)
            {
                case EntryChoice.KeyClone:
                    _entryMenu.Close();
                    BeginKeyClone(player, target);
                    break;

                case EntryChoice.BreakWindow:
                    _entryMenu.Close();
                    StartWindowSmashEntry(player, target);
                    break;

                case EntryChoice.Cancelled:
                    _entryMenu.Close();
                    break;
            }
        }

        private bool TryCatchDistantEntryAttempt(Ped player)
        {
            int tryingHandle = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (tryingHandle == 0 || tryingHandle == _breakInTargetHandle)
                return false;

            Vehicle tryingVeh = Entity.FromHandle(tryingHandle) as Vehicle;
            if (!VehicleFilter.CanTargetForEntry(tryingVeh, _clonedVehicles))
                return false;

            if (Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(tryingVeh)) > DoorTriggerRange)
                return false;

            player.Task.ClearAll();
            _entryMenu.Open(tryingVeh);
            return true;
        }

        private void TrackOngoingBreakIn(Ped player)
        {
            if (_breakInTargetHandle == -1 || Game.GameTime < _breakInGraceUntil)
                return;

            int tryingHandle = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (tryingHandle != _breakInTargetHandle)
                _breakInTargetHandle = -1;
        }

        private void BeginKeyClone(Ped player, Vehicle target)
        {
            GTA.UI.Screen.ShowSubtitle("Key Clone selected - minigame wiring up next.", 2500);
        }

        private void StartWindowSmashEntry(Ped player, Vehicle target)
        {
            if (target == null || !target.Exists())
                return;

            _breakInTargetHandle = target.Handle;
            _breakInGraceUntil = Game.GameTime + BreakTaskGraceMs;

            target.LockStatus = VehicleLockStatus.CanBeBrokenInto;
            Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, target.Handle, -1, -1, 1.0f, 1, 0);
        }

        private static bool IsTooFarFromDoor(Ped player, Vehicle target)
        {
            float dist = Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(target));
            return dist > MenuCancelRange;
        }

        private void FlushDespawnedVehicles()
        {
            if (Game.GameTime < _nextCleanupAt)
                return;

            _nextCleanupAt = Game.GameTime + HandleCleanupIntervalMs;
            if (_clonedVehicles.Count == 0)
                return;

            _clonedVehicles.RemoveWhere(handle => !Function.Call<bool>(Hash.DOES_ENTITY_EXIST, handle));
        }

        private static void DrawHelpText(string message)
        {
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_HELP, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, message);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_HELP, 0, false, false, -1);
        }
    }
}
