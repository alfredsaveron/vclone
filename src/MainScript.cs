using System;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using VClone.Core;
using VClone.Minigame;
using VClone.UI;
using VClone.Unlock;
using VClone.Vehicles;

namespace VClone
{
    public sealed class MainScript : Script
    {
        private const float DoorPromptRange = 2.15f;
        private const int TargetScanIntervalMs = 150;

        private readonly EntryPromptMenu _doorPrompt = new EntryPromptMenu();
        private readonly KeyCloneMinigame _clonerMinigame = new KeyCloneMinigame();
        private readonly VehicleEntryController _entryController = new VehicleEntryController();
        private readonly UnlockMissionManager _unlockManager = new UnlockMissionManager();
        private readonly ClonedVehicleSellService _sellService = new ClonedVehicleSellService();

        private Vehicle _nearbyTarget;
        private int _nextTargetScanAt;
        private int _consecutiveCloneWantedCount;

        public MainScript()
        {
            _doorPrompt.Warmup();
            _clonerMinigame.Warmup();

            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += OnAborted;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            _unlockManager.HandleKeyDown(e.KeyCode);
        }

        private void OnAborted(object sender, EventArgs e)
        {
            _clonerMinigame.AbortImmediate(Game.Player.Character);
            _unlockManager.Cleanup();
            _sellService.Dispose();
        }

        private void OnTick(object sender, EventArgs e)
        {
            Ped player = Game.Player.Character;
            PlayableCharacter character = CharacterTheme.Identify(player);

            _entryController.TickBackground(player);
            _unlockManager.Tick(player, character);
            _sellService.Tick(player, CharacterTheme.For(character));

            if (!CanRunClonerOnFoot(player, character))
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

            UpdateDoorPrompt(player, CharacterTheme.For(character));
        }

        private void TickActiveMinigame(Ped player)
        {
            Vehicle cloneTarget = _clonerMinigame.TargetVehicle;
            MinigameOutcome outcome = _clonerMinigame.UpdateAndDraw(player);

            if (outcome == MinigameOutcome.Succeeded)
            {
                int wantedBefore = Game.Player.WantedLevel;
                _entryController.CompleteClonedEntry(player, cloneTarget);
                ApplyRestrictedZoneWanted(player.Position);
                WitnessAlertService.CheckAndAlert(player, cloneTarget.Handle);

                if (Game.Player.WantedLevel > wantedBefore)
                {
                    _consecutiveCloneWantedCount++;
                    if (_consecutiveCloneWantedCount >= 2)
                    {
                        _consecutiveCloneWantedCount = 0;
                        SendHackerHeatSms(CharacterTheme.For(CharacterTheme.Identify(player)));
                    }
                }
                else
                {
                    _consecutiveCloneWantedCount = 0;
                }

                _sellService.RegisterClonedVehicle(cloneTarget, CharacterTheme.For(CharacterTheme.Identify(player)));
            }
            else if (outcome == MinigameOutcome.Cancelled)
            {
                _doorPrompt.SetCooldown(300);
            }
        }

        private void UpdateDoorPrompt(Ped player, CharacterTheme theme)
        {
            if (player.Speed > 5.0f)
            {
                _nearbyTarget = null;
                return;
            }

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

            EntryChoice choice = _doorPrompt.UpdateAndDraw(_nearbyTarget, theme);
            switch (choice)
            {
                case EntryChoice.KeyClone:
                    Vehicle targetToClone = _nearbyTarget;
                    _nearbyTarget = null;
                    _doorPrompt.SetCooldown(400);
                    _clonerMinigame.Start(player, targetToClone, theme);
                    break;

                case EntryChoice.SmashWindow:
                    _entryController.StartSmashWindowEntry(player, _nearbyTarget);
                    _nearbyTarget = null;
                    break;
            }
        }

        private static void SendHackerHeatSms(CharacterTheme theme)
        {
            if (theme != null)
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", theme.PhoneSoundSet, true);
            }

            Function.Call(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, "Too much noise. Cool it.");
            Function.Call(
                Hash.END_TEXT_COMMAND_THEFEED_POST_MESSAGETEXT,
                "CHAR_MP_FM_CONTACT",
                "CHAR_MP_FM_CONTACT",
                false,
                1,
                "UNKNOWN",
                string.Empty
            );
            Function.Call(Hash.END_TEXT_COMMAND_THEFEED_POST_TICKER, false, true);
        }

        private static readonly Vector3[] RestrictedCloneZones =
        {
            new Vector3(441.2f, -981.9f, 30.7f),
            new Vector3(-1108.4f, -845.1f, 19.3f),
            new Vector3(638.5f, 1.7f, 82.8f),
            new Vector3(826.8f, -1290.0f, 28.2f),
            new Vector3(1853.2f, 3686.5f, 34.3f),
            new Vector3(-448.2f, 6008.1f, 31.7f),
            new Vector3(360.5f, -1584.4f, 29.3f),
            new Vector3(-561.0f, -131.0f, 38.0f),
            new Vector3(-695.0f, 47.0f, 44.0f)
        };

        private static void ApplyRestrictedZoneWanted(Vector3 position)
        {
            if (Game.Player.WantedLevel >= 1)
                return;

            for (int i = 0; i < RestrictedCloneZones.Length; i++)
            {
                if (Vector3.Distance(position, RestrictedCloneZones[i]) <= 50.0f)
                {
                    Game.Player.WantedLevel = 1;
                    return;
                }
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

        private bool CanRunClonerOnFoot(Ped player, PlayableCharacter character)
        {
            if (character == PlayableCharacter.None || _unlockManager.IsBusy)
                return false;

            if (!_unlockManager.IsClonerUnlockedFor(character))
                return false;

            return !player.IsInVehicle() && !player.IsRagdoll;
        }
    }
}
