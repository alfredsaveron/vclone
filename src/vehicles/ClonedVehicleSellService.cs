using System;
using System.Collections.Generic;
using System.Drawing;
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
        private static readonly Vector3 LsiaExitPos = new Vector3(-1159.5f, -1991.5f, 13.2f);
        private const float SellPromptRange = 14.0f;
        private const int SmsDelayMs = 30000;
        private const double SellCooldownMinutes = 15.0;

        private readonly HashSet<int> _clonedHandles = new HashSet<int>();
        private readonly HashSet<int> _smsSentHandles = new HashSet<int>();
        private readonly Dictionary<int, int> _clonedAt = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _crashCounts = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _lastCrashAt = new Dictionary<int, int>();
        private readonly Random _rng = new Random();

        private Blip _lsiaBlip;
        private PlayableCharacter _blipOwner = PlayableCharacter.None;
        private bool _menuDismissedForVisit;
        private int _selectedIndex;
        private DateTime _lastSellUtc = DateTime.MinValue;
        private Vehicle _pendingDeleteVehicle;
        private int _pendingDeleteDeadline;

        public void RegisterClonedVehicle(Vehicle vehicle, CharacterTheme theme)
        {
            if (vehicle == null || !vehicle.Exists())
                return;

            _clonedHandles.Add(vehicle.Handle);
            if (!_clonedAt.ContainsKey(vehicle.Handle))
            {
                _clonedAt[vehicle.Handle] = Game.GameTime;
            }
        }

        public void Tick(Ped player, CharacterTheme theme)
        {
            ProcessPendingSoldVehicle(player);

            if (player == null || !player.Exists() || !player.IsInVehicle())
            {
                RemoveBlip();
                _menuDismissedForVisit = false;
                _selectedIndex = 0;
                return;
            }

            Vehicle veh = player.CurrentVehicle;
            if (veh == null || !veh.Exists() || !_clonedHandles.Contains(veh.Handle))
            {
                RemoveBlip();
                _menuDismissedForVisit = false;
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
            TrySendDelayedLuxurySms(veh, theme);

            if (Vector3.Distance(veh.Position, LsiaCustomsPos) > SellPromptRange)
            {
                _menuDismissedForVisit = false;
                _selectedIndex = 0;
                return;
            }

            if (_menuDismissedForVisit)
                return;

            int price = CalculateSellPrice(veh);
            DrawCustomsMenu(price, onCooldown, remainingCooldown);

            if (Game.IsControlJustPressed(Control.FrontendUp) || Game.IsControlJustPressed(Control.FrontendDown))
            {
                _selectedIndex = _selectedIndex == 0 ? 1 : 0;
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "NAV_UP_DOWN", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
            }
            else if (Game.IsControlJustPressed(Control.FrontendAccept))
            {
                if (_selectedIndex == 0)
                {
                    if (onCooldown)
                    {
                        Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "ERROR", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                    }
                    else
                    {
                        SellVehicle(player, veh, price);
                    }
                }
                else
                {
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                    _menuDismissedForVisit = true;
                }
            }
            else if (Game.IsControlJustPressed(Control.FrontendCancel))
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                _menuDismissedForVisit = true;
            }
        }

        public void Dispose()
        {
            RemoveBlip();
        }

        private void DrawCustomsMenu(int price, bool onCooldown, TimeSpan remaining)
        {
            float x = 0.08f;
            float y = 0.16f;
            float width = 0.24f;

            ContainerElement header = new ContainerElement(
                new PointF(x * 1280f, y * 720f),
                new SizeF(width * 1280f, 34f),
                Color.FromArgb(220, 15, 15, 15)
            );
            header.Items.Add(new TextElement(
                "LOS SANTOS CUSTOMS",
                new PointF(10f, 6f),
                0.36f,
                Color.White,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left
            ));
            header.Draw();

            string sellLabel = onCooldown
                ? "Sell (" + (int)remaining.TotalMinutes + "m " + remaining.Seconds.ToString("D2") + "s)"
                : "Sell ($" + price.ToString("N0") + ")";

            DrawMenuRow(x, y + 0.048f, width, sellLabel, _selectedIndex == 0, onCooldown);
            DrawMenuRow(x, y + 0.092f, width, "Repair / Modify", _selectedIndex == 1, false);
        }

        private static void DrawMenuRow(float x, float y, float width, string label, bool selected, bool disabled)
        {
            Color bg = selected ? Color.FromArgb(235, 240, 240, 240) : Color.FromArgb(190, 20, 20, 20);
            Color fg = disabled
                ? (selected ? Color.FromArgb(255, 110, 110, 110) : Color.FromArgb(255, 130, 130, 130))
                : (selected ? Color.Black : Color.White);

            ContainerElement row = new ContainerElement(
                new PointF(x * 1280f, y * 720f),
                new SizeF(width * 1280f, 30f),
                bg
            );
            row.Items.Add(new TextElement(
                label,
                new PointF(10f, 4f),
                0.33f,
                fg,
                GTA.UI.Font.ChaletLondon,
                Alignment.Left
            ));
            row.Draw();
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

        private TimeSpan GetRemainingCooldown()
        {
            if (_lastSellUtc == DateTime.MinValue)
                return TimeSpan.Zero;

            TimeSpan elapsed = DateTime.UtcNow - _lastSellUtc;
            TimeSpan total = TimeSpan.FromMinutes(SellCooldownMinutes);
            return elapsed < total ? total - elapsed : TimeSpan.Zero;
        }

        private void ProcessPendingSoldVehicle(Ped player)
        {
            if (_pendingDeleteVehicle == null)
                return;

            if (!_pendingDeleteVehicle.Exists())
            {
                _pendingDeleteVehicle = null;
                return;
            }

            bool playerStillInside = player != null && player.Exists() && player.IsInVehicle(_pendingDeleteVehicle);
            if (!playerStillInside || Game.GameTime >= _pendingDeleteDeadline)
            {
                _pendingDeleteVehicle.IsPersistent = false;
                _pendingDeleteVehicle.Delete();
                _pendingDeleteVehicle = null;
            }
        }

        private void SellVehicle(Ped player, Vehicle veh, int price)
        {
            _clonedHandles.Remove(veh.Handle);
            _smsSentHandles.Remove(veh.Handle);
            _clonedAt.Remove(veh.Handle);
            _crashCounts.Remove(veh.Handle);
            _lastCrashAt.Remove(veh.Handle);
            _menuDismissedForVisit = false;
            _lastSellUtc = DateTime.UtcNow;

            Game.Player.Money += price;
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "LOCAL_PLYR_CASH_COUNTER_COMPLETE", "DLC_HEISTS_GENERAL_FRONTEND_SOUNDS", true);

            TaskSequence walkOut = new TaskSequence();
            walkOut.AddTask.LeaveVehicle(veh, LeaveVehicleFlags.None);
            walkOut.AddTask.GoTo(LsiaExitPos);
            walkOut.Close();
            player.Task.PerformSequence(walkOut);
            walkOut.Dispose();

            _pendingDeleteVehicle = veh;
            _pendingDeleteDeadline = Game.GameTime + 4000;

            Notification.Show("~g~Vehicle sold for $" + price.ToString("N0") + ".");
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
