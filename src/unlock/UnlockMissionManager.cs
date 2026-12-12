using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using VClone.Core;
using Control = GTA.Control;

namespace VClone.Unlock
{
    public sealed class UnlockMissionManager
    {
        private const string SecretNumber = "555";
        private const string HackerModelName = "hc_hacker";
        private const string PhoneAnimDict = "cellphone@";
        private const string PhoneAnimLoop = "cellphone_text_read_base";
        private const int RightHandPropBone = 28422;

        private const float PedSpawnRadius = 120f;
        private const float PedDespawnRadius = 160f;
        private const float InteractRange = 2.35f;

        // paleto bay house porch for michael, port of south ls dock for trevor
        private static readonly Vector3 MichaelContactPos = new Vector3(-14.6f, 6557.2f, 31.92f);
        private const float MichaelContactHeading = 225f;

        private static readonly Vector3 TrevorContactPos = new Vector3(1196.4f, -3253.5f, 7.10f);
        private const float TrevorContactHeading = 90f;

        private enum CallSequenceStage
        {
            Idle,
            FirstBeep,
            SecondBeep,
            HangUp
        }

        private readonly UnlockSaveStore _store = new UnlockSaveStore();

        private string _dialBuffer = string.Empty;
        private bool _phoneWasOpen;

        private CallSequenceStage _callStage;
        private PlayableCharacter _callCharacter;
        private int _callNextAt;

        private PlayableCharacter _blipOwner = PlayableCharacter.None;
        private Blip _activeBlip;
        private Ped _hackerPed;
        private PlayableCharacter _hackerOwner = PlayableCharacter.None;

        private bool _downloading;
        private PlayableCharacter _downloadingCharacter;
        private int _downloadEndAt;
        private int _nextDownloadBeepAt;
        private Prop _downloadPhoneProp;

        public bool IsBusy => _downloading || _callStage != CallSequenceStage.Idle;

        public bool IsClonerUnlockedFor(PlayableCharacter character)
        {
            return _store.IsUnlocked(character);
        }

        public void HandleKeyDown(Keys key)
        {
            Ped player = Game.Player.Character;
            PlayableCharacter character = CharacterTheme.Identify(player);

            if (character != PlayableCharacter.Michael && character != PlayableCharacter.Trevor)
                return;

            if (_store.IsUnlocked(character) || _callStage != CallSequenceStage.Idle)
                return;

            if (!IsInGamePhoneOpen(player))
                return;

            char digit = MapKeyToDigit(key);
            if (digit != '\0')
            {
                _dialBuffer += digit;
                if (_dialBuffer.Length > 12)
                    _dialBuffer = _dialBuffer.Substring(_dialBuffer.Length - 12);
                return;
            }

            if (key == Keys.Back && _dialBuffer.Length > 0)
            {
                _dialBuffer = _dialBuffer.Substring(0, _dialBuffer.Length - 1);
                return;
            }

            // space = call on gta pc dialpad, enter also supported just in case
            if ((key == Keys.Space || key == Keys.Enter) && _dialBuffer.EndsWith(SecretNumber))
            {
                _dialBuffer = string.Empty;
                StartSecretCallSequence(character);
            }
        }

        public void Tick(Ped player, PlayableCharacter character)
        {
            TrackPhoneOpenState(player);

            if (_callStage != CallSequenceStage.Idle)
            {
                TickSecretCallSequence(player);
                return;
            }

            if (_downloading)
            {
                TickDownloadSequence(player);
                return;
            }

            SyncMissionBlip(character);
            UpdateHackerPed(player, character);
        }

        // cleanup blip + spawned hacker on script reload so no duplicates stay on map
        public void Cleanup()
        {
            DeleteDownloadPhone();
            RemoveBlip();
            DespawnHackerPed();
            _downloading = false;
            _callStage = CallSequenceStage.Idle;
        }

        private void TrackPhoneOpenState(Ped player)
        {
            bool open = player != null && player.Exists() && IsInGamePhoneOpen(player);
            if (!open && _phoneWasOpen)
                _dialBuffer = string.Empty;

            _phoneWasOpen = open;
        }

        private void StartSecretCallSequence(PlayableCharacter character)
        {
            _callCharacter = character;
            _callStage = CallSequenceStage.FirstBeep;
            _callNextAt = Game.GameTime + 120;
        }

        private void TickSecretCallSequence(Ped player)
        {
            if (Game.GameTime < _callNextAt)
                return;

            CharacterTheme theme = CharacterTheme.For(_callCharacter);

            switch (_callStage)
            {
                case CallSequenceStage.FirstBeep:
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "CONFIRM_BEEP", "HUD_MINI_GAME_SOUNDSET", true);
                    _callStage = CallSequenceStage.SecondBeep;
                    _callNextAt = Game.GameTime + 280;
                    break;

                case CallSequenceStage.SecondBeep:
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "CONFIRM_BEEP", "HUD_MINI_GAME_SOUNDSET", true);
                    _callStage = CallSequenceStage.HangUp;
                    _callNextAt = Game.GameTime + 320;
                    break;

                case CallSequenceStage.HangUp:
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Hang_Up", theme.PhoneSoundSet, true);
                    Function.Call(Hash.DESTROY_MOBILE_PHONE);
                    if (player != null && player.Exists())
                        Function.Call(Hash.TASK_USE_MOBILE_PHONE, player.Handle, false);

                    bool alreadyActive = _store.IsMissionActive(_callCharacter);
                    _store.SetMissionActive(_callCharacter);
                    SyncMissionBlip(_callCharacter);

                    string locationText = _callCharacter == PlayableCharacter.Michael
                        ? "Paleto Bay"
                        : "Port of South Los Santos";

                    string msg = alreadyActive
                        ? $"~b~Unknown:~s~ Location is already marked in {locationText}."
                        : $"~b~Unknown:~s~ Location marked in {locationText}. Come get the app.";

                    Notification.Show(msg);
                    _callStage = CallSequenceStage.Idle;
                    break;
            }
        }

        private void SyncMissionBlip(PlayableCharacter currentChar)
        {
            bool shouldShow = _store.IsMissionActive(currentChar);
            if (!shouldShow)
            {
                if (_activeBlip != null)
                    RemoveBlip();
                return;
            }

            if (_activeBlip != null && _activeBlip.Exists() && _blipOwner == currentChar)
                return;

            RemoveBlip();

            Vector3 pos = GetContactPosition(currentChar);
            CharacterTheme theme = CharacterTheme.For(currentChar);

            _activeBlip = World.CreateBlip(pos);
            _activeBlip.Sprite = BlipSprite.Keycard;
            _activeBlip.Color = theme.BlipColor;
            _activeBlip.Name = "Key Cloner Contact";
            _activeBlip.IsShortRange = false;
            _blipOwner = currentChar;
        }

        private void UpdateHackerPed(Ped player, PlayableCharacter currentChar)
        {
            if (!_store.IsMissionActive(currentChar) || player == null || !player.Exists())
            {
                if (_hackerPed != null)
                    DespawnHackerPed();
                return;
            }

            if (_hackerPed != null && _hackerOwner != currentChar)
                DespawnHackerPed();

            Vector3 spot = GetContactPosition(currentChar);
            float dist = Vector3.Distance(player.Position, spot);

            if (_hackerPed == null || !_hackerPed.Exists())
            {
                if (dist <= PedSpawnRadius)
                    SpawnHackerPed(currentChar, spot, GetContactHeading(currentChar));
                return;
            }

            if (dist > PedDespawnRadius)
            {
                DespawnHackerPed();
                return;
            }

            if (player.IsInVehicle() || player.IsRagdoll)
                return;

            float pedDist = Vector3.Distance(player.Position, _hackerPed.Position);
            if (pedDist > InteractRange)
                return;

            Game.DisableControlThisFrame(Control.Context);
            DrawHelpText("Press ~INPUT_CONTEXT~ to Download App.");

            if (Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)Control.Context))
                StartDownloadSequence(player, currentChar);
        }

        private void SpawnHackerPed(PlayableCharacter owner, Vector3 pos, float heading)
        {
            var model = new Model(HackerModelName);
            if (!model.IsLoaded)
            {
                model.Request();
                return;
            }

            // snap ped cleanly onto ground z so he never floats
            var outZ = new OutputArgument();
            float spawnZ = Function.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, pos.X, pos.Y, pos.Z + 2.0f, outZ, false)
                ? outZ.GetResult<float>()
                : pos.Z;

            Ped ped = World.CreatePed(model, new Vector3(pos.X, pos.Y, spawnZ), heading);
            model.MarkAsNoLongerNeeded();

            if (ped == null || !ped.Exists())
                return;

            ped.IsInvincible = true;
            ped.BlockPermanentEvents = true;
            ped.IsPersistent = true;
            Function.Call(Hash.SET_PED_CAN_RAGDOLL, ped.Handle, false);
            Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, ped.Handle, "WORLD_HUMAN_STAND_MOBILE", 0, true);

            _hackerPed = ped;
            _hackerOwner = owner;
        }

        private void StartDownloadSequence(Ped player, PlayableCharacter character)
        {
            _downloading = true;
            _downloadingCharacter = character;
            _downloadEndAt = Game.GameTime + 2200;
            _nextDownloadBeepAt = Game.GameTime + 150;

            if (_hackerPed != null && _hackerPed.Exists())
            {
                Vector3 dir = _hackerPed.Position - player.Position;
                if (dir.LengthSquared() > 0.001f)
                    player.Heading = Function.Call<float>(Hash.GET_HEADING_FROM_VECTOR_2D, dir.X, dir.Y);
            }

            Function.Call(Hash.SET_CURRENT_PED_WEAPON, player.Handle, unchecked((int)WeaponHash.Unarmed), true);
            Function.Call(Hash.REQUEST_ANIM_DICT, PhoneAnimDict);

            CharacterTheme theme = CharacterTheme.For(character);
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Menu_Accept", theme.PhoneSoundSet, true);

            AttachDownloadPhone(player);
            GTA.UI.Screen.ShowSubtitle("Downloading VClone app...", 2100);
        }

        private void TickDownloadSequence(Ped player)
        {
            if (player == null || !player.Exists() || !player.IsAlive)
            {
                DeleteDownloadPhone();
                _downloading = false;
                return;
            }

            SuppressDownloadControls();

            if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PhoneAnimDict) &&
                !Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, player.Handle, PhoneAnimDict, PhoneAnimLoop, 3))
            {
                Function.Call(
                    Hash.TASK_PLAY_ANIM,
                    player.Handle,
                    PhoneAnimDict,
                    PhoneAnimLoop,
                    4.0f, -4.0f, -1, 49, 0.0f,
                    false, false, false
                );
            }

            if (Game.GameTime >= _nextDownloadBeepAt)
            {
                _nextDownloadBeepAt = Game.GameTime + 190;
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "PIN_BUTTON", "ATM_SOUNDS", true);
            }

            if (Game.GameTime < _downloadEndAt)
                return;

            DeleteDownloadPhone();
            Function.Call(Hash.CLEAR_PED_SECONDARY_TASK, player.Handle);
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Hack_Success", "DLC_HEIST_BIOLAB_PREP_HACKING_SOUNDS", true);

            _store.MarkUnlocked(_downloadingCharacter);
            RemoveBlip();

            if (_hackerPed != null && _hackerPed.Exists())
            {
                _hackerPed.BlockPermanentEvents = false;
                _hackerPed.IsInvincible = false;
                Function.Call(Hash.CLEAR_PED_TASKS, _hackerPed.Handle);
                Function.Call(Hash.TASK_WANDER_STANDARD, _hackerPed.Handle, 10.0f, 10);
                _hackerPed.MarkAsNoLongerNeeded();
                _hackerPed = null;
            }

            Notification.Show("~g~VClone App Installed.~s~ You can now clone vehicle keys.");
            _downloading = false;
        }

        private void AttachDownloadPhone(Ped player)
        {
            var model = new Model("prop_player_phone_01");
            if (!model.IsLoaded)
                model.Request(300);

            if (!model.IsLoaded)
                return;

            Vector3 pos = player.Position;
            int handle = Function.Call<int>(Hash.CREATE_OBJECT, model.Hash, pos.X, pos.Y, pos.Z + 0.2f, false, true, false);
            model.MarkAsNoLongerNeeded();

            if (handle == 0)
                return;

            _downloadPhoneProp = Entity.FromHandle(handle) as Prop;
            int bone = Function.Call<int>(Hash.GET_PED_BONE_INDEX, player.Handle, RightHandPropBone);
            Function.Call(
                Hash.ATTACH_ENTITY_TO_ENTITY,
                handle, player.Handle, bone,
                0f, 0f, 0f, 0f, 0f, 0f,
                true, true, false, false, 2, true
            );
        }

        private void DeleteDownloadPhone()
        {
            if (_downloadPhoneProp != null)
            {
                try
                {
                    if (_downloadPhoneProp.Exists())
                    {
                        _downloadPhoneProp.IsVisible = false;
                        _downloadPhoneProp.Delete();
                    }
                }
                catch
                {
                }
                _downloadPhoneProp = null;
            }
        }

        private void RemoveBlip()
        {
            if (_activeBlip != null)
            {
                try
                {
                    if (_activeBlip.Exists())
                        _activeBlip.Delete();
                }
                catch
                {
                }
                _activeBlip = null;
            }
            _blipOwner = PlayableCharacter.None;
        }

        private void DespawnHackerPed()
        {
            if (_hackerPed != null)
            {
                try
                {
                    if (_hackerPed.Exists())
                        _hackerPed.Delete();
                }
                catch
                {
                }
                _hackerPed = null;
            }
            _hackerOwner = PlayableCharacter.None;
        }

        private static bool IsInGamePhoneOpen(Ped player)
        {
            if (Function.Call<bool>(Hash.IS_PED_RUNNING_MOBILE_PHONE_TASK, player.Handle))
                return true;

            int contactsHash = Game.GenerateHash("appcontacts");
            return Function.Call<int>(Hash.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH, contactsHash) > 0;
        }

        private static char MapKeyToDigit(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
                return (char)('0' + (key - Keys.D0));
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
                return (char)('0' + (key - Keys.NumPad0));
            return '\0';
        }

        private static Vector3 GetContactPosition(PlayableCharacter character)
        {
            return character == PlayableCharacter.Michael ? MichaelContactPos : TrevorContactPos;
        }

        private static float GetContactHeading(PlayableCharacter character)
        {
            return character == PlayableCharacter.Michael ? MichaelContactHeading : TrevorContactHeading;
        }

        private static void SuppressDownloadControls()
        {
            Game.DisableControlThisFrame(Control.MoveLeftRight);
            Game.DisableControlThisFrame(Control.MoveUpDown);
            Game.DisableControlThisFrame(Control.Attack);
            Game.DisableControlThisFrame(Control.Aim);
            Game.DisableControlThisFrame(Control.Enter);
            Game.DisableControlThisFrame(Control.Phone);
            Game.DisableControlThisFrame(Control.Context);
        }

        private static void DrawHelpText(string message)
        {
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_HELP, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, message);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_HELP, 0, false, false, -1);
        }
    }
}
