using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using VClone.Core;

namespace VClone.Vehicles
{
    public sealed class ClonedVehicleSellService
    {
        private static readonly Vector3 LsiaCustomsPos = new Vector3(-1155.5f, -2007.1f, 13.2f);
        private const float SellPromptRange = 14.0f;

        private readonly HashSet<int> _clonedHandles = new HashSet<int>();
        private readonly HashSet<int> _smsSentHandles = new HashSet<int>();
        private readonly Dictionary<int, int> _crashCounts = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _lastCrashAt = new Dictionary<int, int>();
        private readonly Random _rng = new Random();

        private Blip _lsiaBlip;
        private PlayableCharacter _blipOwner = PlayableCharacter.None;

        public void RegisterClonedVehicle(Vehicle vehicle, CharacterTheme theme)
        {
            if (vehicle == null || !vehicle.Exists())
                return;

            _clonedHandles.Add(vehicle.Handle);

            if (IsLuxuryClass(vehicle.ClassType) && _smsSentHandles.Add(vehicle.Handle))
            {
                SendMysteriousSms(theme);
            }
        }

        public void Tick(Ped player, CharacterTheme theme)
        {
            if (theme != null)
            {
                SyncBlip(theme);
            }

            if (player == null || !player.Exists() || !player.IsInVehicle())
                return;

            Vehicle veh = player.CurrentVehicle;
            if (veh == null || !veh.Exists() || !_clonedHandles.Contains(veh.Handle))
                return;

            if (veh.Driver != player)
                return;

            TrackVehicleCrash(veh);

            if (Vector3.Distance(veh.Position, LsiaCustomsPos) > SellPromptRange)
                return;

            int price = CalculateSellPrice(veh);
            Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ to sell cloned vehicle ($" + price.ToString("N0") + ").~n~Drive inside to repair or modify.");

            if (Game.IsControlJustPressed(0, Control.Context))
            {
                SellVehicle(player, veh, price);
            }
        }

        public void Dispose()
        {
            RemoveBlip();
        }

        private void SyncBlip(CharacterTheme theme)
        {
            if (_lsiaBlip != null && _lsiaBlip.Exists() && _blipOwner == theme.Character)
                return;

            RemoveBlip();

            _lsiaBlip = World.CreateBlip(LsiaCustomsPos);
            _lsiaBlip.Sprite = (BlipSprite)402;
            _lsiaBlip.Color = theme.BlipColor;
            _lsiaBlip.Name = "Los Santos Customs";
            _lsiaBlip.IsShortRange = true;
            _blipOwner = theme.Character;
        }

        private void RemoveBlip()
        {
            if (_lsiaBlip != null)
            {
                try
                {
                    if (_lsiaBlip.Exists())
                        _lsiaBlip.Delete();
                }
                catch
                {
                }

                _lsiaBlip = null;
            }

            _blipOwner = PlayableCharacter.None;
        }

        private void SellVehicle(Ped player, Vehicle veh, int price)
        {
            _clonedHandles.Remove(veh.Handle);
            _smsSentHandles.Remove(veh.Handle);
            _crashCounts.Remove(veh.Handle);
            _lastCrashAt.Remove(veh.Handle);

            Game.Player.Money += price;
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "LOCAL_PLYR_CASH_COUNTER_COMPLETE", "DLC_HEISTS_GENERAL_FRONTEND_SOUNDS", true);

            player.Task.LeaveVehicle(veh, true);
            veh.IsPersistent = false;
            veh.Delete();

            Notification.PostTicker("~g~Vehicle sold for $" + price.ToString("N0") + ".", false);
        }

        private void TrackVehicleCrash(Vehicle veh)
        {
            if (veh.Speed < 3.0f)
                return;

            if (!Function.Call<bool>(Hash.HAS_ENTITY_COLLIDED_WITH_ANYTHING, veh.Handle))
                return;

            int now = Game.GameTime;
            int lastAt;
            if (_lastCrashAt.TryGetValue(veh.Handle, out lastAt) && now - lastAt < 800)
                return;

            _lastCrashAt[veh.Handle] = now;

            int count;
            _crashCounts.TryGetValue(veh.Handle, out count);
            _crashCounts[veh.Handle] = count + 1;
        }

        private int CalculateSellPrice(Vehicle veh)
        {
            int basePrice;
            switch (veh.ClassType)
            {
                case VehicleClass.Super:
                    basePrice = 38000;
                    break;
                case VehicleClass.SportsClassics:
                    basePrice = 26000;
                    break;
                case VehicleClass.Sports:
                    basePrice = 22000;
                    break;
                case VehicleClass.Muscle:
                case VehicleClass.Coupes:
                    basePrice = 13000;
                    break;
                case VehicleClass.SUVs:
                case VehicleClass.Sedans:
                    basePrice = 10000;
                    break;
                default:
                    basePrice = 6000;
                    break;
            }

            int modelVariance = (Math.Abs(veh.Model.Hash) % 9) * 650;
            float bodyFactor = Math.Max(0.35f, Math.Min(1.0f, veh.BodyHealth / 1000.0f));
            float engineFactor = Math.Max(0.45f, Math.Min(1.0f, veh.EngineHealth / 1000.0f));
            float healthFactor = (bodyFactor + engineFactor) * 0.5f;

            int crashes;
            _crashCounts.TryGetValue(veh.Handle, out crashes);
            float crashPenalty = 1.0f - Math.Min(0.65f, crashes * 0.07f);

            return Math.Max(500, (int)((basePrice + modelVariance) * healthFactor * crashPenalty));
        }

        private static bool IsLuxuryClass(VehicleClass vehicleClass)
        {
            return vehicleClass == VehicleClass.Super ||
                   vehicleClass == VehicleClass.Sports ||
                   vehicleClass == VehicleClass.SportsClassics;
        }

        private void SendMysteriousSms(CharacterTheme theme)
        {
            if (theme != null)
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", theme.PhoneSoundSet, true);
            }

            string[] messages =
            {
                "Clean ride. Ever thought about selling it? LSIA Customs.",
                "Nice wheels. Quiet buyer waiting near LSIA Customs.",
                "That car's worth good cash. Bring it to LSIA Customs if you're selling."
            };

            string body = messages[_rng.Next(messages.Length)];

            Function.Call(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, body);
            Function.Call(
                Hash.END_TEXT_COMMAND_THEFEED_POST_MESSAGETEXT,
                "CHAR_DEFAULT",
                "CHAR_DEFAULT",
                false,
                1,
                "UNKNOWN",
                string.Empty
            );
            Function.Call(Hash.END_TEXT_COMMAND_THEFEED_POST_TICKER, false, true);
        }
    }
}
