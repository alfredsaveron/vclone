using GTA;
using GTA.Math;
using GTA.Native;

namespace VClone.Core
{
    public static class WitnessAlertService
    {
        private const float HearRange = 5.0f;
        private const float SightRange = 12.0f;
        private const int CopPedType = 6;

        // nearby peds snitch and give 1 star if they hear/see glass break
        public static void CheckAndAlert(Ped player, int vehicleHandle)
        {
            if (player == null || !player.Exists())
                return;

            Vector3 crimePos = player.Position;
            if (Entity.FromHandle(vehicleHandle) is Vehicle veh && veh.Exists())
                crimePos = veh.Position;

            bool sneaking = Function.Call<bool>(Hash.GET_PED_STEALTH_MOVEMENT, player.Handle);
            float hearRange = sneaking ? HearRange * 0.5f : HearRange;
            float sightRange = sneaking ? SightRange * 0.5f : SightRange;

            Ped[] nearbyPeds;
            try
            {
                nearbyPeds = World.GetNearbyPeds(crimePos, sightRange);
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
                bool heardGlass = dist <= hearRange;
                bool sawSmash = dist <= sightRange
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
            if (pedType != CopPedType && !closestWitness.IsInVehicle())
                Function.Call(Hash.TASK_REACT_AND_FLEE_PED, closestWitness.Handle, player.Handle);
        }
    }
}
