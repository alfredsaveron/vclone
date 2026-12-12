using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace VClone
{
    public static class VehicleFilter
    {
        private const int DriverDoorIndex = 0;
        private const int DriverWindowIndex = 0;
        private const float MaxParkedSpeed = 0.5f;
        private const float DoorOpenThreshold = 0.08f;

        private static readonly int BuffaloSHash = Game.GenerateHash("buffalo2");

        // TODO: move these to a VClone.ini later
        private static readonly HashSet<int> LuxuryWhitelist = HashModels(
            "superd", "cognoscenti", "cognoscenti2", "cog55", "cog552",
            "schafter2", "schafter3", "schafter4", "schafter5", "schafter6",
            "tailgater", "tailgater2", "stafford", "cinquemila", "deity", "rhinehart",
            "cogcabrio", "exemplar", "f620", "felon", "felon2",
            "windsor", "windsor2", "oracle", "oracle2", "sentinel", "sentinel2", "zion", "zion2",
            "baller2", "baller3", "baller4", "baller5", "baller6", "baller7",
            "dubsta", "dubsta2", "huntley", "rocoto", "xls", "xls2",
            "toros", "novak", "rebla", "jubilee", "astron", "iwagen"
        );

        private static readonly HashSet<int> ClassExceptions = HashModels(
            "blista2", "blista3", "veto", "veto2", "raptor", "caddy", "caddy2", "caddy3"
        );

        public static bool IsFranklin(Ped ped)
        {
            return ped != null
                && ped.Exists()
                && ped.IsAlive
                && ped.Model.Hash == unchecked((int)PedHash.Franklin);
        }

        public static bool IsHighTier(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists() || !vehicle.IsAlive)
                return false;

            Model model = vehicle.Model;
            if (!model.IsCar || ClassExceptions.Contains(model.Hash))
                return false;

            switch (vehicle.ClassType)
            {
                case VehicleClass.Super:
                case VehicleClass.Sports:
                case VehicleClass.SportsClassics:
                    return true;
                default:
                    return LuxuryWhitelist.Contains(model.Hash);
            }
        }

        public static bool CanTargetForEntry(Vehicle vehicle, ISet<int> ignoredHandles)
        {
            if (!IsHighTier(vehicle))
                return false;

            if (ignoredHandles != null && ignoredHandles.Contains(vehicle.Handle))
                return false;

            if (!IsParkedAndEmpty(vehicle))
                return false;

            if (IsMissionRestricted(vehicle.LockStatus) || IsLastDrivenUnlockedCar(vehicle))
                return false;

            // story mode parks franklin's own Buffalo S unlocked in the driveway
            if (IsFranklinsPersonalBuffalo(vehicle))
                return false;

            return IsDriverEntryIntact(vehicle);
        }

        private static bool _poolScanBroken;

        public static Vehicle FindClosestTarget(Ped franklin, float maxDoorDist, ISet<int> ignoredHandles)
        {
            Vector3 playerPos = franklin.Position;
            float searchRadius = maxDoorDist + 4.0f;

            if (!_poolScanBroken)
            {
                try
                {
                    Vehicle[] candidates = World.GetNearbyVehicles(playerPos, searchRadius);
                    return PickBestCandidate(candidates, playerPos, maxDoorDist, ignoredHandles);
                }
                catch
                {
                    // old SHVDN 3.6.0 builds fail pool memory scan on newer GTA patches; fall back to natives
                    _poolScanBroken = true;
                }
            }

            return FindViaNativeProbe(franklin, playerPos, maxDoorDist, searchRadius, ignoredHandles);
        }

        private static Vehicle PickBestCandidate(
            Vehicle[] candidates,
            Vector3 playerPos,
            float maxDoorDist,
            ISet<int> ignoredHandles)
        {
            Vehicle chosen = null;
            float chosenDist = maxDoorDist;
            float nearestRegularDoor = float.MaxValue;

            foreach (Vehicle veh in candidates)
            {
                if (veh == null || !veh.Exists() || !veh.IsAlive || !veh.Model.IsCar)
                    continue;

                float doorDist = Vector3.Distance(playerPos, GetDriverDoorWorldPos(veh));

                if (CanTargetForEntry(veh, ignoredHandles))
                {
                    if (doorDist <= chosenDist)
                    {
                        chosen = veh;
                        chosenDist = doorDist;
                    }
                }
                else if (doorDist < nearestRegularDoor)
                {
                    nearestRegularDoor = doorDist;
                }
            }

            if (chosen != null && nearestRegularDoor + 0.3f < chosenDist)
                return null;

            return chosen;
        }

        private static Vehicle FindViaNativeProbe(
            Ped franklin,
            Vector3 playerPos,
            float maxDoorDist,
            float searchRadius,
            ISet<int> ignoredHandles)
        {
            Vector3 forward = playerPos + franklin.ForwardVector * 2.2f;
            int shapeHandle = Function.Call<int>(
                Hash.START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE,
                playerPos.X, playerPos.Y, playerPos.Z + 0.3f,
                forward.X, forward.Y, forward.Z - 0.2f,
                2, franklin.Handle, 7
            );

            var hit = new OutputArgument();
            var endCoords = new OutputArgument();
            var surfaceNormal = new OutputArgument();
            var entityHit = new OutputArgument();
            Function.Call<int>(Hash.GET_SHAPE_TEST_RESULT, shapeHandle, hit, endCoords, surfaceNormal, entityHit);

            Vehicle candidate = null;
            if (hit.GetResult<bool>())
                candidate = Entity.FromHandle(entityHit.GetResult<int>()) as Vehicle;

            if (candidate == null)
            {
                int closestHandle = Function.Call<int>(
                    Hash.GET_CLOSEST_VEHICLE,
                    playerPos.X, playerPos.Y, playerPos.Z,
                    searchRadius, 0, 70
                );
                if (closestHandle != 0)
                    candidate = Entity.FromHandle(closestHandle) as Vehicle;
            }

            if (candidate == null || !CanTargetForEntry(candidate, ignoredHandles))
                return null;

            float doorDist = Vector3.Distance(playerPos, GetDriverDoorWorldPos(candidate));
            return doorDist <= maxDoorDist ? candidate : null;
        }

        public static Vector3 GetDriverDoorWorldPos(Vehicle vehicle)
        {
            int bone = Function.Call<int>(Hash.GET_ENTITY_BONE_INDEX_BY_NAME, vehicle.Handle, "handle_dside_f");
            if (bone == -1)
                bone = Function.Call<int>(Hash.GET_ENTITY_BONE_INDEX_BY_NAME, vehicle.Handle, "door_dside_f");

            if (bone != -1)
                return Function.Call<Vector3>(Hash.GET_WORLD_POSITION_OF_ENTITY_BONE, vehicle.Handle, bone);

            return vehicle.GetOffsetPosition(new Vector3(-0.95f, 0.0f, 0.0f));
        }

        public static string GetReadableName(Vehicle vehicle)
        {
            string gameName = Function.Call<string>(Hash.GET_DISPLAY_NAME_FROM_VEHICLE_MODEL, vehicle.Model.Hash);
            string localized = Game.GetLocalizedString(gameName);

            if (string.IsNullOrWhiteSpace(localized) || localized == "CARNOTFOUND")
                return gameName ?? "VEHICLE";

            return localized;
        }

        private static bool IsParkedAndEmpty(Vehicle vehicle)
        {
            if (vehicle.Speed >= MaxParkedSpeed || vehicle.IsEngineRunning)
                return false;

            return vehicle.IsSeatFree(VehicleSeat.Driver) && vehicle.PassengerCount == 0;
        }

        private static bool IsMissionRestricted(VehicleLockStatus status)
        {
            return status == VehicleLockStatus.PlayerCannotEnter
                || status == VehicleLockStatus.PlayerCannotLeaveCanBeBrokenIntoPersist
                || status == VehicleLockStatus.IgnoredByPlayer;
        }

        private static bool IsLastDrivenUnlockedCar(Vehicle vehicle)
        {
            if (vehicle != Game.Player.LastVehicle)
                return false;

            return vehicle.LockStatus == VehicleLockStatus.Unlocked
                || vehicle.LockStatus == VehicleLockStatus.None;
        }

        private static bool IsDriverEntryIntact(Vehicle vehicle)
        {
            int handle = vehicle.Handle;

            if (Function.Call<float>(Hash.GET_VEHICLE_DOOR_ANGLE_RATIO, handle, DriverDoorIndex) > DoorOpenThreshold)
                return false;

            if (Function.Call<bool>(Hash.IS_VEHICLE_DOOR_DAMAGED, handle, DriverDoorIndex))
                return false;

            // NOTE: might want to check convertible roof state later if cabrios act weird here
            return Function.Call<bool>(Hash.IS_VEHICLE_WINDOW_INTACT, handle, DriverWindowIndex);
        }

        private static bool IsFranklinsPersonalBuffalo(Vehicle vehicle)
        {
            if (vehicle.Model.Hash != BuffaloSHash || !vehicle.IsPersistent)
                return false;

            string plate = Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, vehicle.Handle)?.Trim();
            if (string.Equals(plate, "FC1988", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(plate, "FC88", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return vehicle.LockStatus == VehicleLockStatus.Unlocked;
        }

        private static HashSet<int> HashModels(params string[] names)
        {
            var hashes = new HashSet<int>(names.Length);
            foreach (string name in names)
                hashes.Add(Game.GenerateHash(name));

            return hashes;
        }
    }
}
