using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace VClone.Vehicles
{
    public static class VehicleFilter
    {
        private const int DriverDoorIndex = 0;
        private const int DriverWindowIndex = 0;
        private const float MaxParkedSpeed = 0.5f;
        private const float DoorOpenThreshold = 0.08f;

        private static readonly int BuffaloSHash = Game.GenerateHash("buffalo2");
        private static readonly int TailgaterHash = Game.GenerateHash("tailgater");
        private static readonly int BodhiHash = Game.GenerateHash("bodhi2");
        private static bool _poolScanBroken;

        // keep tier list arond for chopshop pricing later
        private static readonly HashSet<int> LuxuryWhitelist = HashModels(
            "superd", "cognoscenti", "cognoscenti2", "cog55", "cog552",
            "schafter2", "schafter3", "schafter4", "schafter5", "schafter6",
            "tailgater", "tailgater2", "stafford", "cinquemila", "deity", "rhinehart",
            "cogcabrio", "exemplar", "f620", "felon", "felon2",
            "windsor", "windsor2", "oracle", "oracle2", "sentinel", "sentinel2", "zion", "zion2",
            "baller2", "baller3", "baller4", "baller5", "baller6", "baller7",
            "dubsta", "dubsta2", "huntley", "rocoto", "xls", "xls2",
            "toros", "novak", "rebla", "jubilee", "astron", "iwagen",
            "komoda", "jugular", "paragon", "vstr", "revolter", "reaper",
            "zentorno", "t20", "osiris", "nero", "tempesta", "krieger",
            "emerus", "ignus", "zeno", "italigtb", "pfister811", "prototipo",
            "tezeract", "tyrant", "xa21", "vagner", "visione"
        );

        private static readonly HashSet<int> ClassExceptions = HashModels(
            "blista2", "blista3", "veto", "veto2", "raptor", "caddy", "caddy2", "caddy3"
        );

        private static readonly HashSet<int> ClassicBeaterHashes = HashModels(
            "tornado", "tornado2", "tornado3", "tornado4",
            "voodoo", "voodoo2", "emperor", "emperor2",
            "surfer", "surfer2", "ratloader", "rebel",
            "peyote", "manana", "regina", "glendale",
            "warrener", "rhapsody", "blade", "buccaneer",
            "chino", "sabregt", "virgo", "vigero",
            "dukes", "stalion", "picador", "slamvan",
            "journey", "camper", "bfinjection", "youga",
            "tornado5", "tornado6", "ratloader2", "rebel2",
            "romero", "hotknife", "frankenstange", "clique",
            "hustler", "tulip", "vamos", "hermes",
            "peyote2", "dynasty", "nebula", "savestra",
            "retinue", "retinue2", "michelli", "fagaloa",
            "cheburek", "issi3", "weevil", "brioso2", "club"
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
            if (vehicle == null || !vehicle.Exists() || !vehicle.IsAlive || !vehicle.Model.IsCar)
                return false;

            if (ignoredHandles != null && ignoredHandles.Contains(vehicle.Handle))
                return false;

            if (!IsParkedAndEmpty(vehicle))
                return false;

            if (IsMissionRestricted(vehicle.LockStatus) || IsLastDrivenUnlockedCar(vehicle))
                return false;

            // skip personal story rides (buffalo s, tailgater, bodhi)
            if (IsProtagonistPersonalCar(vehicle) || IsClassicOrBeaterCar(vehicle))
                return false;

            return HasClosedDoorAndIntactWindow(vehicle);
        }

        private static bool IsClassicOrBeaterCar(Vehicle vehicle)
        {
            if (vehicle.ClassType == VehicleClass.SportsClassics)
                return true;

            return ClassicBeaterHashes.Contains(vehicle.Model.Hash);
        }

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
                    _poolScanBroken = true;
                }
            }

            return FindViaNativeProbe(franklin, playerPos, maxDoorDist, searchRadius, ignoredHandles);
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

        private static Vehicle PickBestCandidate(
            Vehicle[] candidates,
            Vector3 playerPos,
            float maxDoorDist,
            ISet<int> ignoredHandles)
        {
            Vehicle chosen = null;
            float chosenDist = maxDoorDist;
            float nearestUnlockedDoor = float.MaxValue;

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
                else if (doorDist < nearestUnlockedDoor)
                {
                    nearestUnlockedDoor = doorDist;
                }
            }

            if (chosen != null && nearestUnlockedDoor + 0.3f < chosenDist)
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

        private static bool HasClosedDoorAndIntactWindow(Vehicle vehicle)
        {
            int handle = vehicle.Handle;

            // skip caddy/dune etc with no real door or windw
            if (Function.Call<int>(Hash.GET_ENTITY_BONE_INDEX_BY_NAME, handle, "door_dside_f") == -1)
                return false;

            if (Function.Call<float>(Hash.GET_VEHICLE_DOOR_ANGLE_RATIO, handle, DriverDoorIndex) > DoorOpenThreshold)
                return false;

            if (Function.Call<bool>(Hash.IS_VEHICLE_DOOR_DAMAGED, handle, DriverDoorIndex))
                return false;

            return Function.Call<bool>(Hash.IS_VEHICLE_WINDOW_INTACT, handle, DriverWindowIndex);
        }

        private static bool IsProtagonistPersonalCar(Vehicle vehicle)
        {
            int hash = vehicle.Model.Hash;
            bool isStoryModel = hash == BuffaloSHash || hash == TailgaterHash || hash == BodhiHash;
            if (!isStoryModel)
                return false;

            string plate = Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, vehicle.Handle)?.Trim();
            if (string.Equals(plate, "FC1988", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(plate, "FC88", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(plate, "5MDS003", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(plate, "BETTY 32", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (vehicle.PreviouslyOwnedByPlayer &&
                (vehicle.LockStatus == VehicleLockStatus.Unlocked || vehicle.LockStatus == VehicleLockStatus.None))
            {
                return true;
            }

            return vehicle.IsPersistent && vehicle.LockStatus == VehicleLockStatus.Unlocked;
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
