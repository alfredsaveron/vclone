using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace VClone
{
    public sealed class MainScript : Script
    {
        private const float DoorPromptRange = 2.15f;
        private const float WitnessHearRange = 11.0f;
        private const float WitnessSightRange = 24.0f;
        private const int TargetScanIntervalMs = 120;
        private const int HandleCleanupIntervalMs = 10000;
        private const int SmashTaskGraceMs = 2200;
        private const string ForceEntryAnimDict = "veh@std@ds@enter_exit";
        private const string ForceEntryAnimName = "d_force_entry";

        private enum ConvertibleSmashStage
        {
            None,
            LoadingAnim,
            SwingingElbow,
            EnteringCar
        }

        private readonly EntryPromptMenu _doorPrompt = new EntryPromptMenu();
        private readonly KeyCloneMinigame _clonerMinigame = new KeyCloneMinigame();
        private readonly HashSet<int> _clonedVehicles = new HashSet<int>();

        private Vehicle _nearbyTarget;
        private int _nextTargetScanAt;
        private int _nextCleanupAt;

        private int _fobBlinkHandle = -1;
        private int _fobBlinkStep;
        private int _fobBlinkNextAt;

        private int _smashTargetHandle = -1;
        private int _smashGraceUntil;
        private bool _smashAlarmTriggered;

        private ConvertibleSmashStage _cabrioStage;
        private Vehicle _cabrioTarget;
        private int _cabrioStageTime;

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
            FlushDespawnedVehicles();
            TickFobLightBlink();

            Ped player = Game.Player.Character;
            if (!CanRunInteraction(player))
            {
                if (_clonerMinigame.IsActive)
                    _clonerMinigame.AbortImmediate(player);

                ResetInteractionState();
                return;
            }

            if (_clonerMinigame.IsActive)
            {
                Vehicle cloneTarget = _clonerMinigame.TargetVehicle;
                MinigameOutcome outcome = _clonerMinigame.UpdateAndDraw(player);
                if (outcome == MinigameOutcome.Succeeded)
                {
                    CompleteClonedEntry(player, cloneTarget);
                }
                else if (outcome == MinigameOutcome.Cancelled)
                {
                    _doorPrompt.SetCooldown(300);
                }
                return;
            }

            if (_cabrioStage != ConvertibleSmashStage.None)
            {
                TickConvertibleSmashSequence(player);
                return;
            }

            TrackOngoingSmashEntry(player);

            if (TryCatchDistantEntryAttempt(player))
                return;

            if (Game.GameTime >= _nextTargetScanAt)
            {
                _nextTargetScanAt = Game.GameTime + TargetScanIntervalMs;
                _nearbyTarget = VehicleFilter.FindClosestTarget(player, DoorPromptRange, _clonedVehicles);
            }

            if (_nearbyTarget == null || !_nearbyTarget.Exists() || _nearbyTarget.Handle == _smashTargetHandle)
                return;

            if (!VehicleFilter.CanTargetForEntry(_nearbyTarget, _clonedVehicles) ||
                Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(_nearbyTarget)) > DoorPromptRange)
            {
                _nearbyTarget = null;
                return;
            }

            EntryChoice choice = _doorPrompt.UpdateAndDraw(_nearbyTarget);
            switch (choice)
            {
                case EntryChoice.KeyClone:
                    _doorPrompt.SetCooldown(400);
                    BeginKeyClone(player, _nearbyTarget);
                    break;

                case EntryChoice.SmashWindow:
                    StartSmashWindowEntry(player, _nearbyTarget);
                    _nearbyTarget = null;
                    break;
            }
        }

        private static bool CanRunInteraction(Ped player)
        {
            return VehicleFilter.IsFranklin(player)
                && !player.IsInVehicle()
                && !player.IsRagdoll;
        }

        private void ResetInteractionState()
        {
            _nearbyTarget = null;
            _smashTargetHandle = -1;
            _smashAlarmTriggered = false;
            _cabrioStage = ConvertibleSmashStage.None;
            _cabrioTarget = null;
        }

        private bool TryCatchDistantEntryAttempt(Ped player)
        {
            int tryingHandle = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (tryingHandle == 0 || tryingHandle == _smashTargetHandle)
                return false;

            Vehicle tryingVeh = Entity.FromHandle(tryingHandle) as Vehicle;
            if (!VehicleFilter.CanTargetForEntry(tryingVeh, _clonedVehicles))
                return false;

            if (Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(tryingVeh)) > DoorPromptRange)
                return false;

            player.Task.ClearAll();
            _nearbyTarget = tryingVeh;
            _doorPrompt.SetCooldown(250);
            return true;
        }

        private void BeginKeyClone(Ped player, Vehicle target)
        {
            _nearbyTarget = null;
            _clonerMinigame.Start(player, target);
        }

        // disarm alarm + skip hotwire when key is cloned
        private void CompleteClonedEntry(Ped player, Vehicle target)
        {
            if (target == null || !target.Exists())
                return;

            int handle = target.Handle;
            _clonedVehicles.Add(handle);

            // mark persistent so despawn doesnt eat cloned car before chopshop
            target.IsPersistent = true;

            Function.Call(Hash.SET_VEHICLE_ALARM, handle, false);
            Function.Call(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, handle, false);
            target.LockStatus = VehicleLockStatus.Unlocked;

            StartFobLightBlink(handle);
            Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, handle, -1, -1, 1.0f, 1, 0);
        }

        // quick double headlight flash like real keyfob unlock
        private void StartFobLightBlink(int vehicleHandle)
        {
            _fobBlinkHandle = vehicleHandle;
            _fobBlinkStep = 0;
            _fobBlinkNextAt = Game.GameTime;
        }

        private void TickFobLightBlink()
        {
            if (_fobBlinkHandle == -1 || Game.GameTime < _fobBlinkNextAt)
                return;

            if (!Function.Call<bool>(Hash.DOES_ENTITY_EXIST, _fobBlinkHandle))
            {
                _fobBlinkHandle = -1;
                return;
            }

            bool lightsOn = _fobBlinkStep % 2 == 0;
            Function.Call(Hash.SET_VEHICLE_LIGHTS, _fobBlinkHandle, lightsOn ? 2 : 0);
            Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, _fobBlinkHandle, 0, lightsOn);
            Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, _fobBlinkHandle, 1, lightsOn);

            _fobBlinkStep++;
            if (_fobBlinkStep >= 4)
            {
                Function.Call(Hash.SET_VEHICLE_LIGHTS, _fobBlinkHandle, 0);
                Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, _fobBlinkHandle, 0, false);
                Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, _fobBlinkHandle, 1, false);
                _fobBlinkHandle = -1;
                return;
            }

            _fobBlinkNextAt = Game.GameTime + 110;
        }

        private void StartSmashWindowEntry(Ped player, Vehicle target)
        {
            if (target == null || !target.Exists())
                return;

            int handle = target.Handle;
            _smashTargetHandle = handle;
            _smashGraceUntil = Game.GameTime + SmashTaskGraceMs;
            _smashAlarmTriggered = false;

            Function.Call(Hash.ROLL_UP_WINDOW, handle, 0);
            Function.Call(Hash.SET_VEHICLE_ALARM, handle, true);
            Function.Call(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, handle, true);
            target.LockStatus = VehicleLockStatus.CanBeBrokenInto;

            // cabrios skip glass break anim in gta (felon gt etc), force it manualy
            if (Function.Call<bool>(Hash.IS_VEHICLE_A_CONVERTIBLE, handle, false))
            {
                BeginConvertibleSmashSequence(player, target);
                return;
            }

            Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, handle, -1, -1, 1.0f, 1, 0);
        }

        private void BeginConvertibleSmashSequence(Ped player, Vehicle target)
        {
            _cabrioTarget = target;
            _cabrioStage = ConvertibleSmashStage.LoadingAnim;
            _cabrioStageTime = Game.GameTime;

            Vector3 doorPos = VehicleFilter.GetDriverDoorWorldPos(target);
            Vector3 dir = doorPos - player.Position;
            if (dir.LengthSquared() > 0.001f)
                player.Heading = Function.Call<float>(Hash.GET_HEADING_FROM_VECTOR_2D, dir.X, dir.Y);

            Function.Call(Hash.REQUEST_ANIM_DICT, ForceEntryAnimDict);
        }

        private void TickConvertibleSmashSequence(Ped player)
        {
            if (_cabrioTarget == null || !_cabrioTarget.Exists())
            {
                _cabrioStage = ConvertibleSmashStage.None;
                return;
            }

            int handle = _cabrioTarget.Handle;

            switch (_cabrioStage)
            {
                case ConvertibleSmashStage.LoadingAnim:
                    bool loaded = Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, ForceEntryAnimDict);
                    if (!loaded && Game.GameTime - _cabrioStageTime < 300)
                        return;

                    if (loaded)
                    {
                        Function.Call(
                            Hash.TASK_PLAY_ANIM,
                            player.Handle,
                            ForceEntryAnimDict,
                            ForceEntryAnimName,
                            8.0f, -4.0f, 700, 48, 0.0f,
                            false, false, false
                        );
                    }

                    _cabrioStage = ConvertibleSmashStage.SwingingElbow;
                    _cabrioStageTime = Game.GameTime;
                    break;

                case ConvertibleSmashStage.SwingingElbow:
                    int elapsed = Game.GameTime - _cabrioStageTime;
                    if (elapsed >= 360 && !_smashAlarmTriggered)
                        ShatterWindowAndTriggerAlarm(handle);

                    if (elapsed >= 650)
                    {
                        Function.Call(Hash.STOP_ANIM_TASK, player.Handle, ForceEntryAnimDict, ForceEntryAnimName, 4.0f);
                        _cabrioStage = ConvertibleSmashStage.EnteringCar;
                    }
                    break;

                case ConvertibleSmashStage.EnteringCar:
                    _smashGraceUntil = Game.GameTime + SmashTaskGraceMs;
                    Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, handle, -1, -1, 1.0f, 1, 0);
                    _cabrioStage = ConvertibleSmashStage.None;
                    _cabrioTarget = null;
                    break;
            }
        }

        private void TrackOngoingSmashEntry(Ped player)
        {
            if (_smashTargetHandle == -1)
                return;

            if (Function.Call<bool>(Hash.DOES_ENTITY_EXIST, _smashTargetHandle))
            {
                bool windowIntact = Function.Call<bool>(Hash.IS_VEHICLE_WINDOW_INTACT, _smashTargetHandle, 0);
                float doorAngle = Function.Call<float>(Hash.GET_VEHICLE_DOOR_ANGLE_RATIO, _smashTargetHandle, 0);

                // fallback if coupe door opens witout breaking glass
                if (windowIntact && doorAngle > 0.02f)
                {
                    ShatterWindowAndTriggerAlarm(_smashTargetHandle);
                }
                else if (!windowIntact && !_smashAlarmTriggered)
                {
                    Function.Call(Hash.SET_VEHICLE_ALARM, _smashTargetHandle, true);
                    Function.Call(Hash.START_VEHICLE_ALARM, _smashTargetHandle);
                    _smashAlarmTriggered = true;
                    AlertNearbyWitnesses(player, _smashTargetHandle);
                }
            }

            if (Game.GameTime < _smashGraceUntil)
                return;

            int tryingHandle = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (tryingHandle != _smashTargetHandle)
            {
                _smashTargetHandle = -1;
                _smashAlarmTriggered = false;
            }
        }

        private void ShatterWindowAndTriggerAlarm(int vehicleHandle)
        {
            Function.Call(Hash.SMASH_VEHICLE_WINDOW, vehicleHandle, 0);
            Function.Call(Hash.SET_VEHICLE_ALARM, vehicleHandle, true);
            Function.Call(Hash.START_VEHICLE_ALARM, vehicleHandle);
            _smashAlarmTriggered = true;

            AlertNearbyWitnesses(Game.Player.Character, vehicleHandle);
        }

        // nearby peds snitch and give 1 star if they hear/see glass break
        private static void AlertNearbyWitnesses(Ped player, int vehicleHandle)
        {
            if (player == null || !player.Exists())
                return;

            Vector3 crimePos = player.Position;
            if (Entity.FromHandle(vehicleHandle) is Vehicle veh && veh.Exists())
                crimePos = veh.Position;

            Ped[] nearbyPeds;
            try
            {
                nearbyPeds = World.GetNearbyPeds(crimePos, WitnessSightRange);
            }
            catch
            {
                return;
            }

            Ped closestWitness = null;
            float closestDist = float.MaxValue;

            foreach (Ped npc in nearbyPeds)
            {
                if (npc == null || npc.Handle == player.Handle || !npc.Exists() || !npc.IsAlive)
                    continue;

                if (!Function.Call<bool>(Hash.IS_PED_HUMAN, npc.Handle))
                    continue;

                if (Function.Call<bool>(Hash.IS_PED_IN_GROUP, npc.Handle))
                    continue;

                float dist = Vector3.Distance(crimePos, npc.Position);
                bool heardGlass = dist <= WitnessHearRange;
                bool sawSmash = dist <= WitnessSightRange
                    && Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, npc.Handle, player.Handle, 17);

                if (!heardGlass && !sawSmash)
                    continue;

                if (dist < closestDist)
                {
                    closestDist = dist;
                    closestWitness = npc;
                }
            }

            if (closestWitness == null)
                return;

            if (Game.Player.WantedLevel < 1)
            {
                Game.Player.WantedLevel = 1;
                Function.Call(
                    Hash.SET_PLAYER_WANTED_CENTRE_POSITION,
                    Game.Player.Handle,
                    crimePos.X,
                    crimePos.Y,
                    crimePos.Z
                );
            }

            // make civs panic/flee, cops handle 1 star on their own
            int pedType = Function.Call<int>(Hash.GET_PED_TYPE, closestWitness.Handle);
            if (pedType != 6 && !closestWitness.IsInVehicle())
                Function.Call(Hash.TASK_REACT_AND_FLEE_PED, closestWitness.Handle, player.Handle);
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
    }
}
