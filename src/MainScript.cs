using System;
using GTA;
using GTA.Math;
using GTA.Native;
using VClone.Minigame;
using VClone.UI;
using VClone.Vehicles;

namespace VClone
{
    public sealed class MainScript : Script
    {
        private const float DoorPromptRange = 2.15f;
        private const int TargetScanIntervalMs = 120;

        private readonly EntryPromptMenu _doorPrompt = new EntryPromptMenu();
        private readonly KeyCloneMinigame _clonerMinigame = new KeyCloneMinigame();
        private readonly VehicleEntryController _entryController = new VehicleEntryController();

        private Vehicle _nearbyTarget;
        private int _nextTargetScanAt;

        public MainScript()
        {
            Tick += OnTick;
            Aborted += OnAborted;
        }

        private void OnAborted(object sender, EventArgs e)
        {
            _clonerMinigame.AbortImmediate(Game.Player.Character);
        }

        private void OnTick(object sender, EventArgs e)
        {
            Ped player = Game.Player.Character;
            _entryController.TickBackground(player);

            if (!CanRunOnFootInteraction(player))
            {
                if (_clonerMinigame.IsActive)
                    _clonerMinigame.AbortImmediate(player);

                _nearbyTarget = null;
                _entryController.ResetActiveTasks();
                return;
            }

            if (_clonerMinigame.IsActive)
            {
                TickActiveMinigame(player);
                return;
            }

            if (_entryController.IsRunningCabrioSmash)
            {
                _entryController.TickConvertibleSmash(player);
                return;
            }

            _entryController.TrackOngoingSmashEntry(player);

            if (TryCatchDistantEntryAttempt(player))
                return;

            UpdateDoorPrompt(player);
        }

        private void TickActiveMinigame(Ped player)
        {
            Vehicle cloneTarget = _clonerMinigame.TargetVehicle;
            MinigameOutcome outcome = _clonerMinigame.UpdateAndDraw(player);

            if (outcome == MinigameOutcome.Succeeded)
            {
                _entryController.CompleteClonedEntry(player, cloneTarget);
            }
            else if (outcome == MinigameOutcome.Cancelled)
            {
                _doorPrompt.SetCooldown(300);
            }
        }

        private void UpdateDoorPrompt(Ped player)
        {
            if (Game.GameTime >= _nextTargetScanAt)
            {
                _nextTargetScanAt = Game.GameTime + TargetScanIntervalMs;
                _nearbyTarget = VehicleFilter.FindClosestTarget(player, DoorPromptRange, _entryController.KnownUnlockedHandles);
            }

            if (_nearbyTarget == null || !_nearbyTarget.Exists() || _nearbyTarget.Handle == _entryController.ActiveSmashHandle)
                return;

            if (!VehicleFilter.CanTargetForEntry(_nearbyTarget, _entryController.KnownUnlockedHandles) ||
                Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(_nearbyTarget)) > DoorPromptRange)
            {
                _nearbyTarget = null;
                return;
            }

            EntryChoice choice = _doorPrompt.UpdateAndDraw(_nearbyTarget);
            switch (choice)
            {
                case EntryChoice.KeyClone:
                    Vehicle targetToClone = _nearbyTarget;
                    _nearbyTarget = null;
                    _doorPrompt.SetCooldown(400);
                    _clonerMinigame.Start(player, targetToClone);
                    break;

                case EntryChoice.SmashWindow:
                    _entryController.StartSmashWindowEntry(player, _nearbyTarget);
                    _nearbyTarget = null;
                    break;
            }
        }

        private bool TryCatchDistantEntryAttempt(Ped player)
        {
            int tryingHandle = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (tryingHandle == 0 || tryingHandle == _entryController.ActiveSmashHandle)
                return false;

            Vehicle tryingVeh = Entity.FromHandle(tryingHandle) as Vehicle;
            if (!VehicleFilter.CanTargetForEntry(tryingVeh, _entryController.KnownUnlockedHandles))
                return false;

            if (Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(tryingVeh)) > DoorPromptRange)
                return false;

            player.Task.ClearAll();
            _nearbyTarget = tryingVeh;
            _doorPrompt.SetCooldown(250);
            return true;
        }

        private static bool CanRunOnFootInteraction(Ped player)
        {
            return VehicleFilter.IsFranklin(player)
                && !player.IsInVehicle()
                && !player.IsRagdoll;
        }
    }
}
