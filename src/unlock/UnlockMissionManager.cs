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

        private static readonly char[,] DialpadGrid =
        {
            { '1', '2', '3' },
            { '4', '5', '6' },
            { '7', '8', '9' },
            { '*', '0', '#' }
        };

        private enum CallSequenceStage
        {
            Idle,
            FirstBeep,
            SecondBeep,
            HangUp,
            ClosingPhone,
            DelayedSms
        }

        private readonly UnlockSaveStore _store = new UnlockSaveStore();

        private string _keyDialBuffer = string.Empty;
        private string _padDialBuffer = string.Empty;
        private bool _phoneWasOpen;
        private bool _inDialpad;
        private int _padRow;
        private int _padCol;

        private CallSequenceStage _callStage;
        private PlayableCharacter _callCharacter;
        private int _callNextAt;
        private int _closePhoneUntil;
        private bool _callWasAlreadyActive;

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

            if (!CanTriggerUnlockCall(character) || !IsPhoneOpen(player))
                return;

            char digit = MapKeyToDigit(key);
            if (digit != '\0')
            {
                _keyDialBuffer = AppendDigit(_keyDialBuffer, digit);
                return;
            }

            if (key == Keys.Back && _keyDialBuffer.Length > 0)
            {
                _keyDialBuffer = _keyDialBuffer.Substring(0, _keyDialBuffer.Length - 1);
                return;
            }

            if ((key == Keys.Space || key == Keys.Enter) && _keyDialBuffer.EndsWith(SecretNumber))
            {
                ResetDialBuffers();
                StartSecretCallSequence(character);
            }
        }

        public void Tick(Ped player, PlayableCharacter character)
        {
            TrackDialpadNavigation(player, character);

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
            ResetDialBuffers();
            _downloading = false;
            _callStage = CallSequenceStage.Idle;
        }

        // tracks both arrow-key/dpad dialpad navigation and mouse/space call button
        private void TrackDialpadNavigation(Ped player, PlayableCharacter character)
        {
            bool phoneOpen = player != null && player.Exists() && IsPhoneOpen(player);
            if (!phoneOpen)
            {
                if (_phoneWasOpen)
                    ResetDialBuffers();

                _phoneWasOpen = false;
                return;
            }

            _phoneWasOpen = true;
            if (!CanTriggerUnlockCall(character))
                return;

            bool contactsRunning = IsScriptRunning("appcontacts");
            if (!contactsRunning)
            {
                _inDialpad = false;
                _padDialBuffer = string.Empty;
                return;
            }

            bool callBtnPressed = Game.IsControlJustPressed(Control.PhoneExtraOption);

            if (!_inDialpad)
            {
                if (callBtnPressed)
                {
                    if (_keyDialBuffer.EndsWith(SecretNumber))
                    {
                        ResetDialBuffers();
                        StartSecretCallSequence(character);
                        return;
                    }

                    // space inside contacts opens the 3x4 keypad with cursor on 1
                    _inDialpad = true;
                    _padRow = 0;
                    _padCol = 0;
                    _padDialBuffer = string.Empty;
                }
                return;
            }

            if (Game.IsControlJustPressed(Control.PhoneUp))
                _padRow = (_padRow + 3) % 4;
            else if (Game.IsControlJustPressed(Control.PhoneDown))
                _padRow = (_padRow + 1) % 4;
            else if (Game.IsControlJustPressed(Control.PhoneLeft))
                _padCol = (_padCol + 2) % 3;
            else if (Game.IsControlJustPressed(Control.PhoneRight))
                _padCol = (_padCol + 1) % 3;

            if (Game.IsControlJustPressed(Control.PhoneSelect))
                _padDialBuffer = AppendDigit(_padDialBuffer, DialpadGrid[_padRow, _padCol]);

            if (Game.IsControlJustPressed(Control.PhoneCancel))
            {
                if (_padDialBuffer.Length > 0)
                    _padDialBuffer = _padDialBuffer.Substring(0, _padDialBuffer.Length - 1);
                else
                    _inDialpad = false;
            }

            if (callBtnPressed && (_padDialBuffer.EndsWith(SecretNumber) || _keyDialBuffer.EndsWith(SecretNumber)))
            {
                ResetDialBuffers();
                StartSecretCallSequence(character);
            }
        }

        private bool CanTriggerUnlockCall(PlayableCharacter character)
        {
            if (character == PlayableCharacter.None)
                return false;

            return _callStage == CallSequenceStage.Idle;
        }

        private void ResetDialBuffers()
        {
            _keyDialBuffer = string.Empty;
            _padDialBuffer = string.Empty;
            _inDialpad = false;
            _padRow = 0;
            _padCol = 0;
        }

        private void StartSecretCallSequence(PlayableCharacter character)
        {
            // kill appcontacts right away so gta never starts its looping busy beep tone
            Function.Call(Hash.TERMINATE_ALL_SCRIPTS_WITH_THIS_NAME, "appcontacts");

            _callCharacter = character;
            _callStage = CallSequenceStage.FirstBeep;
            _callNextAt = Game.GameTime + 60;
        }

        private void TickSecretCallSequence(Ped player)
        {
            if (_callStage == CallSequenceStage.ClosingPhone)
            {
                if (IsScriptRunning("cellphone_flashhand") && Game.GameTime < _closePhoneUntil)
                {
                    // pulse PhoneCancel so cellphone_controller puts the phone away cleanly
                    Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.PhoneCancel, 1.0f);
                    return;
                }

                Function.Call(Hash.DESTROY_MOBILE_PHONE);
                if (player != null && player.Exists())
                {
                    Function.Call(Hash.TASK_USE_MOBILE_PHONE, player.Handle, false);
                    Function.Call(Hash.CLEAR_PED_SECONDARY_TASK, player.Handle);
                }

                // short pause after hangup before burner sms + blip drop in
                _callStage = CallSequenceStage.DelayedSms;
                _callNextAt = Game.GameTime + 1400;
                return;
            }

            if (Game.GameTime < _callNextAt)
                return;

            CharacterTheme theme = CharacterTheme.For(_callCharacter);

            switch (_callStage)
            {
                case CallSequenceStage.FirstBeep:
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "CONFIRM_BEEP", "HUD_MINI_GAME_SOUNDSET", true);
                    _callStage = CallSequenceStage.SecondBeep;
                    _callNextAt = Game.GameTime + 250;
                    break;

                case CallSequenceStage.SecondBeep:
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "CONFIRM_BEEP", "HUD_MINI_GAME_SOUNDSET", true);
                    _callStage = CallSequenceStage.HangUp;
                    _callNextAt = Game.GameTime + 260;
                    break;

                case CallSequenceStage.HangUp:
                    Function.Call(Hash.TERMINATE_ALL_SCRIPTS_WITH_THIS_NAME, "appcontacts");
                    Function.Call(Hash.DESTROY_MOBILE_PHONE);
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Hang_Up", theme.PhoneSoundSet, true);

                    if (_callCharacter != PlayableCharacter.Franklin && !_store.IsUnlocked(_callCharacter))
                    {
                        _callWasAlreadyActive = _store.IsMissionActive(_callCharacter);
                        _store.SetMissionActive(_callCharacter);
                    }

                    _closePhoneUntil = Game.GameTime + 400;
                    _callStage = CallSequenceStage.ClosingPhone;
                    break;

                case CallSequenceStage.DelayedSms:
                    if (_callCharacter != PlayableCharacter.Franklin && !_store.IsUnlocked(_callCharacter))
                    {
                        SyncMissionBlip(_callCharacter);
                    }

                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", theme.PhoneSoundSet, true);

                    string body = _callCharacter == PlayableCharacter.Franklin || _store.IsUnlocked(_callCharacter)
                        ? "You already carry the signal. Don't call this number again."
                        : (_callWasAlreadyActive
                            ? "Line's dead."
                            : (_callCharacter == PlayableCharacter.Michael
                                ? "4401 // No tail."
                                : "Pier 400 // Signal active."));

                    ShowBurnerSms("NO CALLER ID", string.Empty, body);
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
            _activeBlip.Name = "???";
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
            DrawHelpText("Press ~INPUT_CONTEXT~ to sync.");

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

            ShowBurnerSms("NO CALLER ID", string.Empty, "Payload active. Wipe this thread.");
            _downloading = false;
        }

        // dark silhouette anonymous burner sms card
        private static void ShowBurnerSms(string sender, string subject, string body)
        {
            Function.Call(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, body);
            Function.Call(
                Hash.END_TEXT_COMMAND_THEFEED_POST_MESSAGETEXT,
                "CHAR_EPSILON",
                "CHAR_EPSILON",
                true,
                1,
                sender,
                subject
            );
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

        private static bool IsPhoneOpen(Ped player)
        {
            return IsScriptRunning("cellphone_flashhand")
                || IsScriptRunning("appcontacts")
                || Function.Call<bool>(Hash.IS_PED_RUNNING_MOBILE_PHONE_TASK, player.Handle);
        }

        private static bool IsScriptRunning(string scriptName)
        {
            int hash = Game.GenerateHash(scriptName);
            return Function.Call<int>(Hash.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH, hash) > 0;
        }

        private static string AppendDigit(string buffer, char digit)
        {
            string next = buffer + digit;
            return next.Length > 12 ? next.Substring(next.Length - 12) : next;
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
