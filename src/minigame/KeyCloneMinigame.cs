using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using VClone.Core;
using VClone.UI.Assets;
using VClone.Vehicles;
using Control = GTA.Control;

namespace VClone.Minigame
{
    public enum MinigameOutcome
    {
        Running,
        Succeeded,
        Cancelled
    }

    public sealed class KeyCloneMinigame
    {
        private const string PhoneAnimDict = "cellphone@";
        private const string PhoneAnimLoop = "cellphone_text_read_base";
        private const string PhoneAnimOut = "cellphone_text_out";
        private const int RightHandPropBone = 28422;

        // small compact ring matching gta 6 size
        private const float RingDrawSize = 52f;
        private const float PuckDrawSize = 18.5f;
        private const float MaxPuckOffset = 8.8f;

        private const float BodySliceHalfDeg = 4.4f;
        private const float BodySliceStepDeg = 2.8f;
        private const float MicroSliceHalfDeg = 1.1f;
        private const float MicroSliceStepDeg = 0.8f;

        private const float MouseSensitivity = 3.2f;
        private const float MinActiveTilt = 0.42f;
        private const float MaxInteractDistance = 2.65f;
        private const float CancelWalkSpeed = 2.2f;

        private static readonly Color IdlePuckColor = Color.FromArgb(238, 236, 242, 238);

        private readonly Random _rng = new Random();

        private CharacterTheme _activeTheme = CharacterTheme.Franklin;

        private CustomSprite _trackRing;
        private CustomSprite _bodySegment;
        private CustomSprite _microSegment;
        private CustomSprite _mousePuck;
        private CustomSprite _padPuck;
        private bool _spritesReady;

        private Vehicle _targetVehicle;
        private Prop _phoneProp;
        private bool _phoneAttached;
        private bool _loopAnimStarted;
        private int _fullHoldUntil;
        private int _putAwayEndAt;
        private MinigameOutcome _pendingResult;

        private float _aimX;
        private float _aimY;
        private float _aimMagnitude;
        private float _playerAngleDeg;
        private float _sweetSpotDeg;
        private float _sweetHalfWindowDeg;
        private float _fillSpeedPerSec;
        private float _progress;
        private float _displayProgress;
        private int _nextBeepAt;

        public bool IsActive { get; private set; }
        public Vehicle TargetVehicle => _targetVehicle;

        public void Warmup()
        {
            EnsureSprites();
        }

        public void Start(Ped player, Vehicle target, CharacterTheme theme)
        {
            if (player == null || !player.Exists() || target == null || !target.Exists())
                return;

            AbortImmediate(player);
            EnsureSprites();

            _activeTheme = theme ?? CharacterTheme.Franklin;
            _targetVehicle = target;
            _progress = 0f;
            _displayProgress = 0f;
            _aimX = 0f;
            _aimY = 0f;
            _aimMagnitude = 0f;
            _playerAngleDeg = 0f;
            _pendingResult = MinigameOutcome.Running;
            _fullHoldUntil = 0;
            _putAwayEndAt = 0;
            _loopAnimStarted = false;

            bool highTier = VehicleFilter.IsHighTier(target);
            _sweetHalfWindowDeg = highTier ? 16f : 23f;
            _fillSpeedPerSec = highTier ? 0.28f : 0.42f;
            _sweetSpotDeg = (float)(_rng.NextDouble() * 360.0);

            TurnNaturallyTowardDoor(player, target);

            // disarm weapon so gun doesnt clip thru phone
            Function.Call(Hash.SET_CURRENT_PED_WEAPON, player.Handle, unchecked((int)WeaponHash.Unarmed), true);
            Function.Call(Hash.REQUEST_ANIM_DICT, PhoneAnimDict);

            int modelHash = Game.GenerateHash("prop_player_phone_01");
            Function.Call(Hash.REQUEST_MODEL, modelHash);

            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Menu_Accept", _activeTheme.PhoneSoundSet, true);

            IsActive = true;
        }

        public MinigameOutcome UpdateAndDraw(Ped franklin)
        {
            if (!IsActive)
                return MinigameOutcome.Cancelled;

            if (!IsStateValid(franklin))
            {
                AbortImmediate(franklin);
                return MinigameOutcome.Cancelled;
            }

            if (_putAwayEndAt > 0)
            {
                if (Game.GameTime >= _putAwayEndAt)
                {
                    MinigameOutcome done = _pendingResult;
                    AbortImmediate(franklin);
                    return done;
                }

                SuppressPlayerControls();
                return MinigameOutcome.Running;
            }

            SuppressPlayerControls();
            TickPhonePropAndAnim(franklin);

            bool usingKeyboard = Function.Call<bool>(Hash.IS_USING_KEYBOARD_AND_MOUSE, 0);

            // brief beat showing full 100% closed ring before putting phone away
            if (_fullHoldUntil > 0)
            {
                DrawCompactRing(_targetVehicle, 0f, usingKeyboard);
                if (Game.GameTime >= _fullHoldUntil)
                {
                    _fullHoldUntil = 0;
                    BeginPutAway(franklin, MinigameOutcome.Succeeded);
                }
                return MinigameOutcome.Running;
            }

            if (WasCancelPressed() || DidPlayerWalkAway(franklin))
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Put_Away", _activeTheme.PhoneSoundSet, true);
                BeginPutAway(franklin, MinigameOutcome.Cancelled);
                return MinigameOutcome.Running;
            }

            UpdateAimVector(usingKeyboard);

            float deltaDeg = _aimMagnitude >= MinActiveTilt
                ? ShortestAngleDiff(_playerAngleDeg, _sweetSpotDeg)
                : 180f;

            UpdateProgressAndAudio(deltaDeg);
            DrawCompactRing(_targetVehicle, deltaDeg, usingKeyboard);

            if (_progress >= 1.0f && _displayProgress >= 1.0f)
            {
                _progress = 1.0f;
                _displayProgress = 1.0f;
                _fullHoldUntil = Game.GameTime + 150;
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Hack_Success", "DLC_HEIST_BIOLAB_PREP_HACKING_SOUNDS", true);
            }

            return MinigameOutcome.Running;
        }

        // clean up prop via Entity.Delete so shvdn never throws InvalidCastException
        public void AbortImmediate(Ped franklin)
        {
            DeletePhoneProp();

            if (franklin != null && franklin.Exists())
            {
                Function.Call(Hash.CLEAR_PED_SECONDARY_TASK, franklin.Handle);
                franklin.Task.ClearAll();
            }

            IsActive = false;
            _targetVehicle = null;
            _fullHoldUntil = 0;
            _putAwayEndAt = 0;
            _loopAnimStarted = false;
        }

        private void BeginPutAway(Ped franklin, MinigameOutcome outcome)
        {
            _pendingResult = outcome;
            _putAwayEndAt = Game.GameTime + 280;

            if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PhoneAnimDict))
            {
                Function.Call(
                    Hash.TASK_PLAY_ANIM,
                    franklin.Handle,
                    PhoneAnimDict,
                    PhoneAnimOut,
                    4.0f, -4.0f, 260, 48, 0.0f,
                    false, false, false
                );
            }
        }

        private void TickPhonePropAndAnim(Ped franklin)
        {
            if (!_phoneAttached)
            {
                int modelHash = Game.GenerateHash("prop_player_phone_01");
                if (Function.Call<bool>(Hash.HAS_MODEL_LOADED, modelHash))
                {
                    Vector3 pos = franklin.Position;
                    int handle = Function.Call<int>(
                        Hash.CREATE_OBJECT,
                        modelHash,
                        pos.X, pos.Y, pos.Z + 0.2f,
                        false, true, false
                    );

                    if (handle != 0)
                    {
                        _phoneProp = Entity.FromHandle(handle) as Prop;
                        Function.Call(Hash.SET_ENTITY_AS_MISSION_ENTITY, handle, true, true);

                        int boneIdx = Function.Call<int>(Hash.GET_PED_BONE_INDEX, franklin.Handle, RightHandPropBone);
                        Function.Call(
                            Hash.ATTACH_ENTITY_TO_ENTITY,
                            handle,
                            franklin.Handle,
                            boneIdx,
                            0.0f, 0.0f, 0.0f,
                            0.0f, 0.0f, 0.0f,
                            true, true, false, false, 2, true
                        );
                    }

                    Function.Call(Hash.SET_MODEL_AS_NO_LONGER_NEEDED, modelHash);
                    _phoneAttached = true;
                }
            }

            if (_loopAnimStarted || !Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PhoneAnimDict))
                return;

            Function.Call(
                Hash.TASK_PLAY_ANIM,
                franklin.Handle,
                PhoneAnimDict,
                PhoneAnimLoop,
                4.0f, -4.0f, -1, 49, 0.0f,
                false, false, false
            );
            _loopAnimStarted = true;
        }

        private void DeletePhoneProp()
        {
            // hide + delete directly without physics detach so phone never drops to pavement
            if (_phoneProp != null)
            {
                try
                {
                    if (_phoneProp.Exists())
                    {
                        _phoneProp.IsVisible = false;
                        _phoneProp.Delete();
                    }
                }
                catch
                {
                }
                _phoneProp = null;
            }

            _phoneAttached = false;
        }

        private void UpdateAimVector(bool usingKeyboard)
        {
            float dx = Function.Call<float>(Hash.GET_DISABLED_CONTROL_NORMAL, 0, (int)Control.LookLeftRight);
            float dy = Function.Call<float>(Hash.GET_DISABLED_CONTROL_NORMAL, 0, (int)Control.LookUpDown);

            if (usingKeyboard)
            {
                _aimX += dx * MouseSensitivity;
                _aimY += dy * MouseSensitivity;

                float len = (float)Math.Sqrt(_aimX * _aimX + _aimY * _aimY);
                if (len > 1.0f)
                {
                    _aimX /= len;
                    _aimY /= len;
                    len = 1.0f;
                }
                _aimMagnitude = len;
            }
            else
            {
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                _aimX = len > 1f ? dx / len : dx;
                _aimY = len > 1f ? dy / len : dy;
                _aimMagnitude = Math.Min(1f, len);
            }

            if (_aimMagnitude >= 0.15f)
            {
                float deg = (float)(Math.Atan2(_aimX, -_aimY) * (180.0 / Math.PI));
                if (deg < 0f)
                    deg += 360f;
                _playerAngleDeg = deg;
            }
        }

        private void UpdateProgressAndAudio(float deltaDeg)
        {
            float dt = Game.LastFrameTime;
            bool insideSweet = deltaDeg <= _sweetHalfWindowDeg;
            bool insideWarm = deltaDeg <= _sweetHalfWindowDeg * 2.4f;

            if (insideSweet)
            {
                float centerBonus = 1.0f - (deltaDeg / _sweetHalfWindowDeg) * 0.2f;
                _progress = Math.Min(1.0f, _progress + _fillSpeedPerSec * centerBonus * dt);
            }
            else if (insideWarm)
            {
                _progress = Math.Min(1.0f, _progress + _fillSpeedPerSec * 0.08f * dt);
            }
            else if (_progress > 0f)
            {
                _progress = Math.Max(0f, _progress - 0.18f * dt);
            }

            // smooth lerp so ring fills like liquid instead of stepping
            float lerpFactor = Math.Min(1.0f, dt * 16.0f);
            _displayProgress += (_progress - _displayProgress) * lerpFactor;
            if (_progress >= 1.0f && _displayProgress >= 0.999f)
                _displayProgress = 1.0f;

            if (_aimMagnitude < MinActiveTilt)
                return;

            // distinct electronic capture pulse on sweet spot vs soft phone radar tick while scanning
            int beepInterval = insideSweet ? 95 : (insideWarm ? 230 : 520);
            if (Game.GameTime >= _nextBeepAt)
            {
                _nextBeepAt = Game.GameTime + beepInterval;
                if (insideSweet)
                {
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "PIN_BUTTON", "ATM_SOUNDS", true);
                }
                else
                {
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Menu_Navigate", _activeTheme.PhoneSoundSet, true);
                }
            }
        }

        private void DrawCompactRing(Vehicle vehicle, float deltaDeg, bool usingKeyboard)
        {
            PointF center = GetRingScreenCenter(vehicle);

            _trackRing.Position = center;
            _trackRing.ScaledDraw();

            DrawFluidArc(center, _displayProgress * 360f);

            CustomSprite puck = usingKeyboard ? _mousePuck : _padPuck;
            puck.Position = new PointF(
                center.X + _aimX * MaxPuckOffset,
                center.Y + _aimY * MaxPuckOffset
            );
            puck.Color = ResolvePuckColor(deltaDeg);
            puck.ScaledDraw();
        }

        // sub-degree continuous leading tip so fill never jumps in chunks
        private void DrawFluidArc(PointF center, float totalDeg)
        {
            if (totalDeg <= 0.3f)
                return;

            float fullBodyMin = BodySliceHalfDeg * 2f;
            if (totalDeg < fullBodyMin)
            {
                float microWidth = MicroSliceHalfDeg * 2f;
                if (totalDeg < microWidth)
                {
                    DrawSlice(_microSegment, center, MicroSliceHalfDeg);
                    return;
                }

                for (float rot = MicroSliceHalfDeg; rot < totalDeg - MicroSliceHalfDeg; rot += MicroSliceStepDeg)
                    DrawSlice(_microSegment, center, rot);

                DrawSlice(_microSegment, center, totalDeg - MicroSliceHalfDeg);
                return;
            }

            if (totalDeg >= 359.2f)
            {
                for (float rot = 0f; rot < 360f; rot += BodySliceStepDeg)
                    DrawSlice(_bodySegment, center, rot);
                return;
            }

            for (float rot = BodySliceHalfDeg; rot < totalDeg - BodySliceHalfDeg; rot += BodySliceStepDeg)
                DrawSlice(_bodySegment, center, rot);

            DrawSlice(_bodySegment, center, totalDeg - BodySliceHalfDeg);
        }

        private void DrawSlice(CustomSprite slice, PointF center, float rotationDeg)
        {
            slice.Position = center;
            slice.Rotation = rotationDeg;
            slice.Color = _activeTheme.PrimaryColor;
            slice.ScaledDraw();
        }

        private Color ResolvePuckColor(float deltaDeg)
        {
            if (deltaDeg <= _sweetHalfWindowDeg)
                return _activeTheme.PrimaryColor;

            float warmLimit = _sweetHalfWindowDeg * 2.4f;
            if (deltaDeg <= warmLimit)
            {
                float t = 1f - (deltaDeg - _sweetHalfWindowDeg) / (warmLimit - _sweetHalfWindowDeg);
                return LerpColor(IdlePuckColor, _activeTheme.WarmColor, t);
            }

            return IdlePuckColor;
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t)
            );
        }

        private static PointF GetRingScreenCenter(Vehicle vehicle)
        {
            Vector3 anchor = VehicleFilter.GetDriverDoorWorldPos(vehicle) + new Vector3(0f, 0f, 0.22f);
            var outX = new OutputArgument();
            var outY = new OutputArgument();

            bool onScreen = Function.Call<bool>(
                Hash.GET_SCREEN_COORD_FROM_WORLD_COORD,
                anchor.X,
                anchor.Y,
                anchor.Z,
                outX,
                outY
            );

            float canvasW = Screen.ScaledWidth;
            float canvasH = Screen.Height;

            float x = onScreen ? outX.GetResult<float>() * canvasW + 10f : canvasW * 0.52f;
            float y = onScreen ? outY.GetResult<float>() * canvasH - 8f : canvasH * 0.48f;

            float margin = RingDrawSize;
            x = Math.Max(margin, Math.Min(canvasW - margin, x));
            y = Math.Max(margin, Math.Min(canvasH - margin, y));

            return new PointF(x, y);
        }

        private bool IsStateValid(Ped player)
        {
            if (CharacterTheme.Identify(player) != _activeTheme.Character || player.IsInVehicle() || player.IsRagdoll)
                return false;

            if (_targetVehicle == null || !_targetVehicle.Exists() || !_targetVehicle.IsAlive)
                return false;

            return _targetVehicle.Speed <= 1.0f && _targetVehicle.IsSeatFree(VehicleSeat.Driver);
        }

        private bool DidPlayerWalkAway(Ped player)
        {
            if (player.Speed >= CancelWalkSpeed)
                return true;

            float dist = Vector3.Distance(player.Position, VehicleFilter.GetDriverDoorWorldPos(_targetVehicle));
            return dist > MaxInteractDistance;
        }

        private static bool WasCancelPressed()
        {
            return Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)Control.Aim)
                || Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)Control.PhoneCancel);
        }

        private static float ShortestAngleDiff(float a, float b)
        {
            float diff = Math.Abs(a - b) % 360f;
            return diff > 180f ? 360f - diff : diff;
        }

        // natural smooth turn instead of snapping heading in 1 frame
        private static void TurnNaturallyTowardDoor(Ped player, Vehicle vehicle)
        {
            Vector3 doorPos = VehicleFilter.GetDriverDoorWorldPos(vehicle);
            Function.Call(Hash.TASK_TURN_PED_TO_FACE_COORD, player.Handle, doorPos.X, doorPos.Y, doorPos.Z, 550);
        }

        private void EnsureSprites()
        {
            if (_spritesReady)
                return;

            ClonerSpritePaths paths = ClonerAssetGenerator.EnsureAssets();
            var ringSize = new SizeF(RingDrawSize, RingDrawSize);
            var puckSize = new SizeF(PuckDrawSize, PuckDrawSize);

            _trackRing = new CustomSprite(paths.TrackRingPath, ringSize, PointF.Empty, Color.White, 0f, centered: true);
            _bodySegment = new CustomSprite(paths.BodySegmentPath, ringSize, PointF.Empty, Color.White, 0f, centered: true);
            _microSegment = new CustomSprite(paths.MicroSegmentPath, ringSize, PointF.Empty, Color.White, 0f, centered: true);
            _mousePuck = new CustomSprite(paths.MousePuckPath, puckSize, PointF.Empty, Color.White, 0f, centered: true);
            _padPuck = new CustomSprite(paths.PadPuckPath, puckSize, PointF.Empty, Color.White, 0f, centered: true);
            _spritesReady = true;
        }

        // leave wasd free so walking away naturally cancels the clone
        private static void SuppressPlayerControls()
        {
            Game.DisableControlThisFrame(Control.LookLeftRight);
            Game.DisableControlThisFrame(Control.LookUpDown);
            Game.DisableControlThisFrame(Control.Jump);
            Game.DisableControlThisFrame(Control.Enter);
            Game.DisableControlThisFrame(Control.Context);
            Game.DisableControlThisFrame(Control.Attack);
            Game.DisableControlThisFrame(Control.Aim);
            Game.DisableControlThisFrame(Control.Phone);
            Game.DisableControlThisFrame(Control.PhoneCancel);
            Game.DisableControlThisFrame(Control.SelectWeapon);
            Game.DisableControlThisFrame(Control.MeleeAttackLight);
            Game.DisableControlThisFrame(Control.MeleeAttackHeavy);
            Game.DisableControlThisFrame(Control.MeleeAttackAlternate);
        }
    }
}
