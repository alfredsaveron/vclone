using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using VClone.Core;

namespace VClone.Vehicles
{
    public sealed class VehicleEntryController
    {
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

        private readonly ClonedVehicleRegistry _registry = new ClonedVehicleRegistry();

        private int _fobBlinkHandle = -1;
        private int _fobBlinkStep;
        private int _fobBlinkNextAt;

        private Vehicle _queuedCloneVehicle;
        private int _queuedCloneEnterAt;
        private bool _queuedCloneRetried;

        private int _smashTargetHandle = -1;
        private int _smashGraceUntil;
        private bool _smashAlarmTriggered;

        private ConvertibleSmashStage _cabrioStage;
        private Vehicle _cabrioTarget;
        private int _cabrioStageTime;

        public ClonedVehicleRegistry Registry => _registry;
        public ISet<int> KnownUnlockedHandles => _registry.KnownUnlockedHandles;
        public int ActiveSmashHandle => _smashTargetHandle;
        public bool IsRunningCabrioSmash => _cabrioStage != ConvertibleSmashStage.None;

        public VehicleEntryController()
        {
            _registry.SeedInitialPlayerVehicles();
        }

        public bool IsVehicleCloned(Vehicle vehicle)
        {
            return _registry.IsClonedVehicle(vehicle);
        }

        public void TickBackground(Ped player)
        {
            _registry.Tick(player);
            TickFobLightBlink();
            TickQueuedClonedEntry();
        }

        public void ResetActiveTasks()
        {
            _smashTargetHandle = -1;
            _smashAlarmTriggered = false;
            _cabrioStage = ConvertibleSmashStage.None;
            _cabrioTarget = null;
            _queuedCloneVehicle = null;
        }

        // disarm all gta lock layers + queue clean entry next tick after anim clears
        public void CompleteClonedEntry(Ped player, Vehicle target)
        {
            if (target == null || !target.Exists())
                return;

            int handle = target.Handle;
            _registry.RegisterClonedVehicle(target);

            UnlockAllVehicleLayers(handle, target);
            StartFobLightBlink(handle);

            Function.Call(Hash.CLEAR_PED_SECONDARY_TASK, player.Handle);
            player.Task.ClearAll();

            _queuedCloneVehicle = target;
            _queuedCloneEnterAt = Game.GameTime + 75;
            _queuedCloneRetried = false;
        }

        private static void UnlockAllVehicleLayers(int handle, Vehicle target)
        {
            target.LockStatus = VehicleLockStatus.Unlocked;
            Function.Call(Hash.SET_VEHICLE_DOORS_LOCKED, handle, 1);
            Function.Call(Hash.SET_VEHICLE_DOORS_LOCKED_FOR_ALL_PLAYERS, handle, false);
            Function.Call(Hash.SET_VEHICLE_DOORS_LOCKED_FOR_PLAYER, handle, Game.Player.Handle, false);
            Function.Call(Hash.SET_VEHICLE_IS_CONSIDERED_BY_PLAYER, handle, true);
            Function.Call(Hash.SET_VEHICLE_UNDRIVEABLE, handle, false);
            Function.Call(Hash.SET_VEHICLE_ALARM, handle, false);
            Function.Call(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, handle, false);
        }

        private void TickQueuedClonedEntry()
        {
            if (_queuedCloneVehicle == null || Game.GameTime < _queuedCloneEnterAt)
                return;

            Ped player = Game.Player.Character;
            if (player == null || !player.Exists() || player.IsInVehicle() || !_queuedCloneVehicle.Exists())
            {
                _queuedCloneVehicle = null;
                return;
            }

            int handle = _queuedCloneVehicle.Handle;
            UnlockAllVehicleLayers(handle, _queuedCloneVehicle);

            if (!_queuedCloneRetried)
            {
                Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, handle, 6000, -1, 1.0f, 1, 0);
                _queuedCloneRetried = true;
                _queuedCloneEnterAt = Game.GameTime + 450;
                return;
            }

            int trying = Function.Call<int>(Hash.GET_VEHICLE_PED_IS_TRYING_TO_ENTER, player.Handle);
            if (trying != handle && !player.IsInVehicle())
                Function.Call(Hash.TASK_ENTER_VEHICLE, player.Handle, handle, 6000, -1, 1.0f, 1, 0);

            _queuedCloneVehicle = null;
        }

        public void StartSmashWindowEntry(Ped player, Vehicle target)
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

        public void TickConvertibleSmash(Ped player)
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

        public void TrackOngoingSmashEntry(Ped player)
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
                    WitnessAlertService.CheckAndAlert(player, _smashTargetHandle);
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

        private void ShatterWindowAndTriggerAlarm(int vehicleHandle)
        {
            Function.Call(Hash.SMASH_VEHICLE_WINDOW, vehicleHandle, 0);
            Function.Call(Hash.SET_VEHICLE_ALARM, vehicleHandle, true);
            Function.Call(Hash.START_VEHICLE_ALARM, vehicleHandle);
            _smashAlarmTriggered = true;

            WitnessAlertService.CheckAndAlert(Game.Player.Character, vehicleHandle);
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

            // 3d chirp-chirp straight from the car synced with indicator flash
            if (lightsOn)
            {
                Function.Call(
                    Hash.PLAY_SOUND_FROM_ENTITY,
                    -1,
                    "CONFIRM_BEEP",
                    _fobBlinkHandle,
                    "HUD_MINI_GAME_SOUNDSET",
                    false,
                    0
                );
            }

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
    }
}
