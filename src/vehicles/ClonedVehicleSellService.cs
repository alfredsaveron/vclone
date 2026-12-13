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
        private static readonly Vector3 LsiaSellPos = new Vector3(-1145.0f, -1992.0f, 13.2f);
        private const float SellPromptRange = 6.5f;
        private const int SmsDelayMs = 30000;
        private const double SellCooldownMinutes = 15.0;
        private const double RepairBlockMinutes = 5.0;

        private readonly HashSet<int> _clonedHandles = new HashSet<int>();
        private readonly HashSet<int> _smsSentHandles = new HashSet<int>();
        private readonly HashSet<int> _repairedTooSoon = new HashSet<int>();
        private readonly HashSet<int> _repairSmsSent = new HashSet<int>();
        private readonly Dictionary<int, int> _clonedAt = new Dictionary<int, int>();
        private readonly Dictionary<int, DateTime> _clonedUtc = new Dictionary<int, DateTime>();
        private readonly Dictionary<int, float> _lastBodyHealth = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _lastEngineHealth = new Dictionary<int, float>();
        private readonly Dictionary<int, int> _crashCounts = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _lastCrashAt = new Dictionary<int, int>();
        private readonly Random _rng = new Random();

        private Blip _lsiaBlip;
        private PlayableCharacter _blipOwner = PlayableCharacter.None;
        private DateTime _lastSellUtc = DateTime.MinValue;
        private Vehicle _pendingSellVehicle;
        private int _pendingSellPrice;
        private int _pendingSellAt;
        private int _nextPruneAt;

        private static readonly int BuffaloSHash = Game.GenerateHash("buffalo2");
        private static readonly int TailgaterHash = Game.GenerateHash("tailgater");
        private static readonly int BodhiHash = Game.GenerateHash("bodhi2");

        public void RegisterClonedVehicle(Vehicle vehicle, CharacterTheme theme)
        {
            if (vehicle == null || !vehicle.Exists() || IsProtagonistPersonalCar(vehicle))
                return;

            _clonedHandles.Add(vehicle.Handle);
            if (!_clonedAt.ContainsKey(vehicle.Handle))
            {
                _clonedAt[vehicle.Handle] = Game.GameTime;
                _clonedUtc[vehicle.Handle] = DateTime.UtcNow;
                _lastBodyHealth[vehicle.Handle] = vehicle.BodyHealth;
                _lastEngineHealth[vehicle.Handle] = vehicle.EngineHealth;
            }
        }

        public void Tick(Ped player, CharacterTheme theme)
        {
            if (Game.GameTime >= _nextPruneAt)
            {
                _nextPruneAt = Game.GameTime + 30000;
                PruneMissingHandles();
            }

            if (ProcessPendingSell(player))
                return;

            if (player == null || !player.Exists() || !player.IsInVehicle())
            {
                RemoveBlip();
                return;
            }

            Vehicle veh = player.CurrentVehicle;
            if (veh == null || !veh.Exists() || !_clonedHandles.Contains(veh.Handle))
            {
                RemoveBlip();
                return;
            }

            if (veh.Driver != player)
            {
                RemoveBlip();
                return;
            }

            TimeSpan remainingCooldown = GetRemainingCooldown();
            bool onCooldown = remainingCooldown > TimeSpan.Zero;

            if (onCooldown || theme == null)
            {
                RemoveBlip();
            }
            else
            {
                SyncBlip(theme);
            }

            TrackVehicleCrash(veh);
            TrackEarlyRepair(veh);
            TrySendDelayedLuxurySms(veh, theme);

            if (Vector3.Distance(veh.Position, LsiaSellPos) > SellPromptRange)
                return;

            if (onCooldown)
                return;

            int price = CalculateSellPrice(veh);
            Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ to sell cloned vehicle ($" + price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + ").");

            if (Game.IsControlJustPressed(Control.Context))
            {
                if (_repairedTooSoon.Contains(veh.Handle))
                {
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "ERROR", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                    if (_repairSmsSent.Add(veh.Handle))
                    {
                        SendSarcasticRepairSms(theme);
                    }
                    return;
                }

                SellVehicle(player, veh, price);
            }
        }

        public void Dispose()
        {
            RemoveBlip();
            if (_pendingSellVehicle != null)
            {
                _pendingSellVehicle = null;
                Screen.FadeIn(0);
            }

            _clonedHandles.Clear();
            _smsSentHandles.Clear();
            _repairedTooSoon.Clear();
            _repairSmsSent.Clear();
            _clonedAt.Clear();
            _clonedUtc.Clear();
            _lastBodyHealth.Clear();
            _lastEngineHealth.Clear();
            _crashCounts.Clear();
            _lastCrashAt.Clear();
        }

        private void PruneMissingHandles()
        {
            if (_clonedHandles.Count == 0)
                return;

            List<int> stale = null;
            foreach (int handle in _clonedHandles)
            {
                if (!Function.Call<bool>(Hash.DOES_ENTITY_EXIST, handle))
                {
                    if (stale == null)
                        stale = new List<int>();
                    stale.Add(handle);
                }
            }

            if (stale == null)
                return;

            for (int i = 0; i < stale.Count; i++)
            {
                int h = stale[i];
                _clonedHandles.Remove(h);
                _smsSentHandles.Remove(h);
                _repairedTooSoon.Remove(h);
                _repairSmsSent.Remove(h);
                _clonedAt.Remove(h);
                _clonedUtc.Remove(h);
                _lastBodyHealth.Remove(h);
                _lastEngineHealth.Remove(h);
                _crashCounts.Remove(h);
                _lastCrashAt.Remove(h);
            }
        }

        private void TrySendDelayedLuxurySms(Vehicle veh, CharacterTheme theme)
        {
            if (!IsLuxuryClass(veh.ClassType))
                return;

            if (_smsSentHandles.Contains(veh.Handle))
                return;

            int clonedAt;
            if (!_clonedAt.TryGetValue(veh.Handle, out clonedAt))
                return;

            if (Game.GameTime - clonedAt < SmsDelayMs)
                return;

            _smsSentHandles.Add(veh.Handle);
            SendMechanicSms(theme);
        }

        private void SyncBlip(CharacterTheme theme)
        {
            if (_lsiaBlip != null && _lsiaBlip.Exists() && _blipOwner == theme.Character)
                return;

            RemoveBlip();

            _lsiaBlip = World.CreateBlip(LsiaSellPos);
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

        private TimeSpan GetRemainingCooldown()
        {
            if (_lastSellUtc == DateTime.MinValue)
                return TimeSpan.Zero;

            TimeSpan elapsed = DateTime.UtcNow - _lastSellUtc;
            TimeSpan total = TimeSpan.FromMinutes(SellCooldownMinutes);
            return elapsed < total ? total - elapsed : TimeSpan.Zero;
        }

        private bool ProcessPendingSell(Ped player)
        {
            if (_pendingSellVehicle == null)
                return false;

            if (Game.GameTime < _pendingSellAt)
                return true;

            Vehicle veh = _pendingSellVehicle;
            int price = _pendingSellPrice;
            _pendingSellVehicle = null;

            Game.Player.Money += price;
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "LOCAL_PLYR_CASH_COUNTER_COMPLETE", "DLC_HEISTS_GENERAL_FRONTEND_SOUNDS", true);

            if (player != null && player.Exists())
            {
                player.Task.ClearAllImmediately();
                player.PositionNoOffset = LsiaSellPos;
            }

            if (veh.Exists())
            {
                Function.Call(Hash.SET_ENTITY_AS_MISSION_ENTITY, veh.Handle, true, true);
                veh.Delete();
            }

            Screen.FadeIn(500);
            return true;
        }

        private void SellVehicle(Ped player, Vehicle veh, int price)
        {
            _clonedHandles.Remove(veh.Handle);
            _smsSentHandles.Remove(veh.Handle);
            _repairedTooSoon.Remove(veh.Handle);
            _repairSmsSent.Remove(veh.Handle);
            _clonedAt.Remove(veh.Handle);
            _clonedUtc.Remove(veh.Handle);
            _lastBodyHealth.Remove(veh.Handle);
            _lastEngineHealth.Remove(veh.Handle);
            _crashCounts.Remove(veh.Handle);
            _lastCrashAt.Remove(veh.Handle);
            _lastSellUtc = DateTime.UtcNow;

            _pendingSellVehicle = veh;
            _pendingSellPrice = price;
            _pendingSellAt = Game.GameTime + 550;
            Screen.FadeOut(500);
        }

        private void TrackEarlyRepair(Vehicle veh)
        {
            if (_repairedTooSoon.Contains(veh.Handle))
                return;

            DateTime clonedTime;
            if (!_clonedUtc.TryGetValue(veh.Handle, out clonedTime))
                return;

            float prevBody;
            float prevEngine;
            if (_lastBodyHealth.TryGetValue(veh.Handle, out prevBody) &&
                _lastEngineHealth.TryGetValue(veh.Handle, out prevEngine))
            {
                bool repaired = veh.BodyHealth > prevBody + 50.0f || veh.EngineHealth > prevEngine + 50.0f;
                if (repaired && (DateTime.UtcNow - clonedTime).TotalMinutes < RepairBlockMinutes)
                {
                    _repairedTooSoon.Add(veh.Handle);
                }
            }

            _lastBodyHealth[veh.Handle] = veh.BodyHealth;
            _lastEngineHealth[veh.Handle] = veh.EngineHealth;
        }

        private void SendSarcasticRepairSms(CharacterTheme theme)
        {
            if (theme != null)
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", theme.PhoneSoundSet, true);
            }

            Function.Call(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, "Fresh bondo still wet and you want top dollar? Yeah, pass.");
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
                    basePrice = 14000;
                    break;
                case VehicleClass.SportsClassics:
                    basePrice = 9500;
                    break;
                case VehicleClass.Sports:
                    basePrice = 7000;
                    break;
                case VehicleClass.Muscle:
                case VehicleClass.Coupes:
                    basePrice = 3800;
                    break;
                case VehicleClass.SUVs:
                case VehicleClass.Sedans:
                    basePrice = 2600;
                    break;
                default:
                    basePrice = 1500;
                    break;
            }

            int modelVariance = (Math.Abs(veh.Model.Hash) % 7) * 250;
            float bodyFactor = Math.Max(0.35f, Math.Min(1.0f, veh.BodyHealth / 1000.0f));
            float engineFactor = Math.Max(0.45f, Math.Min(1.0f, veh.EngineHealth / 1000.0f));
            float healthFactor = (bodyFactor + engineFactor) * 0.5f;

            int crashes;
            _crashCounts.TryGetValue(veh.Handle, out crashes);
            float crashPenalty = 1.0f - Math.Min(0.65f, crashes * 0.07f);

            return Math.Max(300, (int)((basePrice + modelVariance) * healthFactor * crashPenalty));
        }

        private static bool IsProtagonistPersonalCar(Vehicle vehicle)
        {
            int hash = vehicle.Model.Hash;
            return hash == BuffaloSHash || hash == TailgaterHash || hash == BodhiHash;
        }

        private static bool IsLuxuryClass(VehicleClass vehicleClass)
        {
            return vehicleClass == VehicleClass.Super ||
                   vehicleClass == VehicleClass.SportsClassics;
        }

        private void SendMechanicSms(CharacterTheme theme)
        {
            if (theme != null)
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", theme.PhoneSoundSet, true);
            }

            string[] messages =
            {
                "Heard you got a hot ride. Bring it to LSIA Customs if you want cash, no questions.",
                "Got a buyer looking for something like that. LSIA Customs.",
                "Need parts off that thing. Swing by LSIA Customs."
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
