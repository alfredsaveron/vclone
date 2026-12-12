using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace VClone.Vehicles
{
    internal sealed class ClonedVehicleRecord
    {
        public int Handle;
        public int ModelHash;
        public Vector3 LastPosition;
        public float LastHeading;
        public int PrimaryColor;
        public int SecondaryColor;
        public string PlateText;
        public bool IsHighTier;
        public int ExpiresAt;
    }

    public sealed class ClonedVehicleRegistry
    {
        // keep cloned cars alive for 30 mins and cap pool at 8 so gta memory stays happy
        private const int RetentionDurationMs = 30 * 60 * 1000;
        private const int MaxSavedClonedCars = 8;
        private const int MaintenanceIntervalMs = 2000;
        private const float RespawnMaxDistance = 105f;
        private const float RespawnMinDistance = 18f;

        private readonly List<ClonedVehicleRecord> _clonedRecords = new List<ClonedVehicleRecord>();
        private readonly HashSet<int> _knownUnlockedHandles = new HashSet<int>();

        private int _nextMaintenanceAt;

        public ISet<int> KnownUnlockedHandles => _knownUnlockedHandles;

        public void SeedInitialPlayerVehicles()
        {
            Ped player = Game.Player.Character;
            if (player != null && player.Exists() && player.IsInVehicle())
            {
                RememberPlayerDrivenVehicle(player.CurrentVehicle);
            }

            Vehicle last = Game.Player.LastVehicle;
            if (last != null && last.Exists() &&
                (last.LockStatus == VehicleLockStatus.Unlocked || last.LockStatus == VehicleLockStatus.None))
            {
                _knownUnlockedHandles.Add(last.Handle);
            }
        }

        // remember any car franklin drives so stepping out of another car doesnt re-lock his ride
        public void RememberPlayerDrivenVehicle(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists())
                return;

            _knownUnlockedHandles.Add(vehicle.Handle);

            ClonedVehicleRecord record = FindRecordByHandle(vehicle.Handle);
            if (record != null)
            {
                record.LastPosition = vehicle.Position;
                record.LastHeading = vehicle.Heading;
                record.ExpiresAt = Game.GameTime + RetentionDurationMs;
            }
        }

        public void RegisterClonedVehicle(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists())
                return;

            int handle = vehicle.Handle;
            _knownUnlockedHandles.Add(handle);
            PinAgainstDespawn(vehicle);

            ClonedVehicleRecord existing = FindRecordByHandle(handle);
            if (existing != null)
            {
                SnapshotVehicleState(vehicle, existing);
                existing.ExpiresAt = Game.GameTime + RetentionDurationMs;
                return;
            }

            while (_clonedRecords.Count >= MaxSavedClonedCars)
            {
                ReleaseRecord(_clonedRecords[0]);
                _clonedRecords.RemoveAt(0);
            }

            var record = new ClonedVehicleRecord
            {
                Handle = handle,
                ModelHash = vehicle.Model.Hash,
                IsHighTier = VehicleFilter.IsHighTier(vehicle),
                ExpiresAt = Game.GameTime + RetentionDurationMs
            };
            SnapshotVehicleState(vehicle, record);
            _clonedRecords.Add(record);
        }

        public bool IsClonedVehicle(Vehicle vehicle)
        {
            return vehicle != null && FindRecordByHandle(vehicle.Handle) != null;
        }

        // ready for chopshop milestone: removes sold car so player cant duplicate-sell it
        public void ConsumeVehicle(Vehicle vehicle)
        {
            if (vehicle == null)
                return;

            int handle = vehicle.Handle;
            _knownUnlockedHandles.Remove(handle);

            for (int i = _clonedRecords.Count - 1; i >= 0; i--)
            {
                if (_clonedRecords[i].Handle == handle)
                    _clonedRecords.RemoveAt(i);
            }
        }

        public void Tick(Ped player)
        {
            if (player != null && player.Exists() && player.IsInVehicle())
            {
                Vehicle current = player.CurrentVehicle;
                if (current != null && current.Exists() && current.Driver == player)
                    RememberPlayerDrivenVehicle(current);
            }

            if (Game.GameTime < _nextMaintenanceAt)
                return;

            _nextMaintenanceAt = Game.GameTime + MaintenanceIntervalMs;
            MaintainClonedVehicles(player);
            PruneDeadKnownHandles();
        }

        private void MaintainClonedVehicles(Ped player)
        {
            int now = Game.GameTime;

            for (int i = _clonedRecords.Count - 1; i >= 0; i--)
            {
                ClonedVehicleRecord rec = _clonedRecords[i];
                Vehicle veh = rec.Handle != 0 ? Entity.FromHandle(rec.Handle) as Vehicle : null;
                bool exists = veh != null && veh.Exists();

                if (exists && !veh.IsAlive)
                {
                    ReleaseVehiclePersistence(veh);
                    _clonedRecords.RemoveAt(i);
                    continue;
                }

                bool playerInside = exists && player != null && player.IsInVehicle(veh);
                if (!playerInside && now >= rec.ExpiresAt)
                {
                    if (exists)
                        ReleaseVehiclePersistence(veh);

                    _clonedRecords.RemoveAt(i);
                    continue;
                }

                if (exists)
                {
                    rec.LastPosition = veh.Position;
                    rec.LastHeading = veh.Heading;

                    // gta clears mission flag when switching cars sometimes, re-pin it
                    if (!veh.IsPersistent)
                        PinAgainstDespawn(veh);

                    continue;
                }

                // if cutscene/streaming wiped entity before timer expired, restore it when player walks back near spot
                if (player != null && player.Exists())
                    TryRestoreWipedVehicle(rec, player.Position);
            }
        }

        private void TryRestoreWipedVehicle(ClonedVehicleRecord rec, Vector3 playerPos)
        {
            float dist = Vector3.Distance(playerPos, rec.LastPosition);
            if (dist < RespawnMinDistance || dist > RespawnMaxDistance)
                return;

            var model = new Model(rec.ModelHash);
            if (!model.IsLoaded)
            {
                model.Request();
                return;
            }

            Vehicle restored = World.CreateVehicle(model, rec.LastPosition, rec.LastHeading);
            model.MarkAsNoLongerNeeded();

            if (restored == null || !restored.Exists())
                return;

            int newHandle = restored.Handle;
            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, newHandle, 5.0f);
            Function.Call(Hash.SET_VEHICLE_COLOURS, newHandle, rec.PrimaryColor, rec.SecondaryColor);

            if (!string.IsNullOrEmpty(rec.PlateText))
                Function.Call(Hash.SET_VEHICLE_NUMBER_PLATE_TEXT, newHandle, rec.PlateText);

            Function.Call(Hash.SET_VEHICLE_ALARM, newHandle, false);
            Function.Call(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, newHandle, false);
            restored.LockStatus = VehicleLockStatus.Unlocked;

            PinAgainstDespawn(restored);

            rec.Handle = newHandle;
            _knownUnlockedHandles.Add(newHandle);
        }

        private static void PinAgainstDespawn(Vehicle vehicle)
        {
            int handle = vehicle.Handle;
            vehicle.IsPersistent = true;
            vehicle.PreviouslyOwnedByPlayer = true;
            Function.Call(Hash.SET_ENTITY_AS_MISSION_ENTITY, handle, true, true);

            // keeps car from falling thru unloaded terrain when driving across the map
            Function.Call(Hash.SET_ENTITY_LOAD_COLLISION_FLAG, handle, true);
        }

        private static void SnapshotVehicleState(Vehicle vehicle, ClonedVehicleRecord record)
        {
            int handle = vehicle.Handle;
            record.LastPosition = vehicle.Position;
            record.LastHeading = vehicle.Heading;
            record.PlateText = Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, handle);

            var pri = new OutputArgument();
            var sec = new OutputArgument();
            Function.Call(Hash.GET_VEHICLE_COLOURS, handle, pri, sec);
            record.PrimaryColor = pri.GetResult<int>();
            record.SecondaryColor = sec.GetResult<int>();
        }

        private void ReleaseRecord(ClonedVehicleRecord rec)
        {
            if (rec.Handle == 0)
                return;

            if (Entity.FromHandle(rec.Handle) is Vehicle veh && veh.Exists())
                ReleaseVehiclePersistence(veh);
        }

        private static void ReleaseVehiclePersistence(Vehicle veh)
        {
            try
            {
                Function.Call(Hash.SET_ENTITY_LOAD_COLLISION_FLAG, veh.Handle, false);
                veh.MarkAsNoLongerNeeded();
            }
            catch
            {
            }
        }

        private ClonedVehicleRecord FindRecordByHandle(int handle)
        {
            for (int i = 0; i < _clonedRecords.Count; i++)
            {
                if (_clonedRecords[i].Handle == handle)
                    return _clonedRecords[i];
            }
            return null;
        }

        private void PruneDeadKnownHandles()
        {
            if (_knownUnlockedHandles.Count == 0)
                return;

            _knownUnlockedHandles.RemoveWhere(handle =>
                !Function.Call<bool>(Hash.DOES_ENTITY_EXIST, handle) && FindRecordByHandle(handle) == null);
        }
    }
}
