using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Control = GTA.Control;

namespace VClone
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
        private const string PhoneAnimIn = "cellphone_text_in";
        private const string PhoneAnimLoop = "cellphone_text_read_base";
        private const string PhoneAnimOut = "cellphone_text_out";
        private const int RightHandPropBone = 28422;

        private const float DialDrawSize = 148f;
        private const int TotalArcSegments = 36;
        private const float MouseSensitivity = 3.4f;
        private const float MaxInteractDistance = 3.3f;

        private static readonly Color ColdColor = Color.FromArgb(235, 145, 160, 152);
        private static readonly Color WarmColor = Color.FromArgb(245, 242, 196, 76);
        private static readonly Color LockedGreen = Color.FromArgb(255, 92, 220, 124);
        private static readonly Color ProgressFillGreen = Color.FromArgb(245, 76, 206, 112);

        private readonly Random _rng = new Random();

        private CustomSprite _dialBase;
        private CustomSprite _arcSegment;
        private CustomSprite _scannerNode;
        private CustomSprite _centerGlyph;
        private bool _spritesReady;

        private Vehicle _targetVehicle;
        private int _phonePropHandle;
        private bool _phoneAttached;
        private bool _loopAnimStarted;
        private int _startedAt;
        private int _putAwayEndAt;
        private MinigameOutcome _pendingResult;

        private float _aimX;
        private float _aimY = -1f;
        private float _playerAngleDeg;
        private float _sweetSpotDeg;
        private float _sweetHalfWindowDeg;
        private float _fillSpeedPerSec;
        private float _progress;
        private int _nextBeepAt;

        public bool IsActive { get; private set; }
        public Vehicle TargetVehicle => _targetVehicle;

        public void Start(Ped franklin, Vehicle target)
        {
            if (franklin == null || !franklin.Exists() || target == null || !target.Exists())
                return;

            AbortImmediate(franklin);
            EnsureSprites();

            _targetVehicle = target;
            _progress = 0f;
            _aimX = 0f;
            _aimY = -1f;
            _playerAngleDeg = 0f;
            _pendingResult = MinigameOutcome.Running;
            _putAwayEndAt = 0;
            _loopAnimStarted = false;
            _startedAt = Game.GameTime;

            // high-end cars get tighter encryption window + slower capture
            bool highTier = VehicleFilter.IsHighTier(target);
            _sweetHalfWindowDeg = highTier ? 15f : 22f;
            _fillSpeedPerSec = highTier ? 0.46f : 0.70f;
            _sweetSpotDeg = 75f + (float)(_rng.NextDouble() * 210.0);

            FaceDriverDoor(franklin, target);

            // disarm weapon so gun doesnt clip thru phone in right hand
            Function.Call(Hash.SET_CURRENT_PED_WEAPON, franklin.Handle, unchecked((int)WeaponHash.Unarmed), true);
            Function.Call(Hash.REQUEST_ANIM_DICT, PhoneAnimDict);

            int modelHash = Game.GenerateHash("prop_player_phone_01");
            Function.Call(Hash.REQUEST_MODEL, modelHash);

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

            SuppressPlayerControls();

            // finish putting phone back in pocket before returning result
            if (_putAwayEndAt > 0)
            {
                if (Game.GameTime >= _putAwayEndAt)
                {
                    MinigameOutcome done = _pendingResult;
                    AbortImmediate(franklin);
                    return done;
                }
                return MinigameOutcome.Running;
            }

            TickPhonePropAndAnim(franklin);

            if (WasCancelPressed())
            {
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                BeginPutAway(franklin, MinigameOutcome.Cancelled);
                return MinigameOutcome.Running;
            }

            UpdateAimAngle();
            float deltaDeg = ShortestAngleDiff(_playerAngleDeg, _sweetSpotDeg);
            UpdateProgressAndAudio(deltaDeg);
            DrawDialHud(_targetVehicle, deltaDeg);

            if (_progress >= 1.0f)
            {
                _progress = 1.0f;
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
                BeginPutAway(franklin, MinigameOutcome.Succeeded);
            }

            return MinigameOutcome.Running;
        }

        // call on script abort so pressing insert never leaves a floating phone in franklins hand
        public void AbortImmediate(Ped franklin)
        {
            DeletePhoneProp();

            if (franklin != null && franklin.Exists())
            {
                Function.Call(Hash.STOP_ANIM_TASK, franklin.Handle, PhoneAnimDict, PhoneAnimIn, 4.0f);
                Function.Call(Hash.STOP_ANIM_TASK, franklin.Handle, PhoneAnimDict, PhoneAnimLoop, 4.0f);
                Function.Call(Hash.STOP_ANIM_TASK, franklin.Handle, PhoneAnimDict, PhoneAnimOut, 4.0f);
            }

            IsActive = false;
            _targetVehicle = null;
            _putAwayEndAt = 0;
            _loopAnimStarted = false;
        }

        private void BeginPutAway(Ped franklin, MinigameOutcome outcome)
        {
            _pendingResult = outcome;
            _putAwayEndAt = Game.GameTime + 420;

            if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PhoneAnimDict))
            {
                Function.Call(
                    Hash.TASK_PLAY_ANIM,
                    franklin.Handle,
                    PhoneAnimDict,
                    PhoneAnimOut,
                    4.0f, -4.0f, 450, 48, 0.0f,
                    false, false, false
                );
            }
        }

        private void TickPhonePropAndAnim(Ped franklin)
        {
            // dont touch CREATE_MOBILE_PHONE native or gta pops up the big 2d hud phone
            if (!_phoneAttached)
            {
                int modelHash = Game.GenerateHash("prop_player_phone_01");
                if (Function.Call<bool>(Hash.HAS_MODEL_LOADED, modelHash))
                {
                    Vector3 pos = franklin.Position;
                    _phonePropHandle = Function.Call<int>(
                        Hash.CREATE_OBJECT,
                        modelHash,
                        pos.X, pos.Y, pos.Z + 0.2f,
                        false, true, false
                    );

                    if (_phonePropHandle != 0)
                    {
                        Function.Call(Hash.SET_ENTITY_AS_MISSION_ENTITY, _phonePropHandle, true, true);
                        int boneIdx = Function.Call<int>(Hash.GET_PED_BONE_INDEX, franklin.Handle, RightHandPropBone);
                        Function.Call(
                            Hash.ATTACH_ENTITY_TO_ENTITY,
                            _phonePropHandle,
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

            if (!Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PhoneAnimDict))
                return;

            if (!_loopAnimStarted)
            {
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
        }

        private void DeletePhoneProp()
        {
            if (_phonePropHandle != 0 && Function.Call<bool>(Hash.DOES_ENTITY_EXIST, _phonePropHandle))
            {
                Function.Call(Hash.DETACH_ENTITY, _phonePropHandle, true, true);
                var arg = new OutputArgument(_phonePropHandle);
                Function.Call(Hash.DELETE_OBJECT, arg);
            }

            _phonePropHandle = 0;
            _phoneAttached = false;
        }

        private void UpdateAimAngle()
        {
            float dx = Function.Call<float>(Hash.GET_DISABLED_CONTROL_NORMAL, 0, (int)Control.LookLeftRight);
            float dy = Function.Call<float>(Hash.GET_DISABLED_CONTROL_NORMAL, 0, (int)Control.LookUpDown);

            bool usingKeyboard = Function.Call<bool>(Hash.IS_USING_KEYBOARD_AND_MOUSE, 0);
            if (usingKeyboard)
            {
                _aimX += dx * MouseSensitivity;
                _aimY += dy * MouseSensitivity;

                float len = (float)Math.Sqrt(_aimX * _aimX + _aimY * _aimY);
                if (len > 1.0f)
                {
                    _aimX /= len;
                    _aimY /= len;
                }
            }
            else if (Math.Abs(dx) > 0.18f || Math.Abs(dy) > 0.18f)
            {
                _aimX = dx;
                _aimY = dy;
            }

            if (_aimX * _aimX + _aimY * _aimY > 0.04f)
            {
                // 0 deg = 12 oclock, clockwise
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
            bool insideWarm = deltaDeg <= _sweetHalfWindowDeg * 2.6f;

            if (insideSweet)
            {
                float accuracyBoost = 1.0f - (deltaDeg / _sweetHalfWindowDeg) * 0.25f;
                _progress += _fillSpeedPerSec * accuracyBoost * dt;
            }
            else if (insideWarm)
            {
                // slight trickle when super close so player feels theyre onto the frequency
                _progress += _fillSpeedPerSec * 0.10f * dt;
            }
            else if (_progress > 0f)
            {
                _progress = Math.Max(0f, _progress - 0.20f * dt);
            }

            // variable radar tick rate based on how close cursor is to signal
            int beepInterval = insideSweet ? 115 : (insideWarm ? 260 : 620);
            if (Game.GameTime >= _nextBeepAt)
            {
                _nextBeepAt = Game.GameTime + beepInterval;
                string sound = insideSweet ? "NAV_LEFT_RIGHT" : "NAV_UP_DOWN";
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, sound, "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
            }
        }

        private void DrawDialHud(Vehicle vehicle, float deltaDeg)
        {
            PointF center = GetDialScreenCenter(vehicle);

            _dialBase.Position = center;
            _dialBase.ScaledDraw();

            int filledCount = (int)Math.Round(_progress * TotalArcSegments);
            for (int i = 0; i < filledCount; i++)
            {
                _arcSegment.Position = center;
                _arcSegment.Rotation = i * (360f / TotalArcSegments);
                _arcSegment.Color = ProgressFillGreen;
                _arcSegment.ScaledDraw();
            }

            Color signalColor = ResolveSignalColor(deltaDeg);

            _scannerNode.Position = center;
            _scannerNode.Rotation = _playerAngleDeg;
            _scannerNode.Color = signalColor;
            _scannerNode.ScaledDraw();

            // subtle pulse on center rf waves when locked onto sweet spot
            float pulse = deltaDeg <= _sweetHalfWindowDeg
                ? 0.85f + 0.15f * (float)Math.Sin(Game.GameTime * 0.018)
                : 0.55f;

            _centerGlyph.Position = center;
            _centerGlyph.Color = Color.FromArgb(
                (int)(signalColor.A * pulse),
                signalColor.R,
                signalColor.G,
                signalColor.B
            );
            _centerGlyph.ScaledDraw();
        }

        private Color ResolveSignalColor(float deltaDeg)
        {
            if (deltaDeg <= _sweetHalfWindowDeg)
                return LockedGreen;

            float warmLimit = _sweetHalfWindowDeg * 2.6f;
            if (deltaDeg <= warmLimit)
            {
                float t = 1f - (deltaDeg - _sweetHalfWindowDeg) / (warmLimit - _sweetHalfWindowDeg);
                return LerpColor(ColdColor, WarmColor, t);
            }

            return ColdColor;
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

        private static PointF GetDialScreenCenter(Vehicle vehicle)
        {
            Vector3 anchor = VehicleFilter.GetDriverDoorWorldPos(vehicle) + new Vector3(0f, 0f, 0.18f);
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

            float x = onScreen ? outX.GetResult<float>() * canvasW + 52f : canvasW * 0.58f;
            float y = onScreen ? outY.GetResult<float>() * canvasH - 12f : canvasH * 0.50f;

            float margin = DialDrawSize * 0.6f;
            x = Math.Max(margin, Math.Min(canvasW - margin, x));
            y = Math.Max(margin, Math.Min(canvasH - margin, y));

            return new PointF(x, y);
        }

        private bool IsStateValid(Ped franklin)
        {
            if (!VehicleFilter.IsFranklin(franklin) || franklin.IsInVehicle() || franklin.IsRagdoll)
                return false;

            if (_targetVehicle == null || !_targetVehicle.Exists() || !_targetVehicle.IsAlive)
                return false;

            if (_targetVehicle.Speed > 1.0f || !_targetVehicle.IsSeatFree(VehicleSeat.Driver))
                return false;

            float dist = Vector3.Distance(franklin.Position, VehicleFilter.GetDriverDoorWorldPos(_targetVehicle));
            return dist <= MaxInteractDistance;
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

        private static void FaceDriverDoor(Ped franklin, Vehicle vehicle)
        {
            Vector3 dir = VehicleFilter.GetDriverDoorWorldPos(vehicle) - franklin.Position;
            if (dir.LengthSquared() > 0.001f)
                franklin.Heading = Function.Call<float>(Hash.GET_HEADING_FROM_VECTOR_2D, dir.X, dir.Y);
        }

        private void EnsureSprites()
        {
            if (_spritesReady)
                return;

            ClonerSpritePaths paths = ClonerAssetGenerator.EnsureAssets();
            var size = new SizeF(DialDrawSize, DialDrawSize);

            _dialBase = new CustomSprite(paths.DialBasePath, size, PointF.Empty, Color.White, 0f, centered: true);
            _arcSegment = new CustomSprite(paths.ArcSegmentPath, size, PointF.Empty, Color.White, 0f, centered: true);
            _scannerNode = new CustomSprite(paths.ScannerNodePath, size, PointF.Empty, Color.White, 0f, centered: true);
            _centerGlyph = new CustomSprite(paths.CenterGlyphPath, size, PointF.Empty, Color.White, 0f, centered: true);
            _spritesReady = true;
        }

        private static void SuppressPlayerControls()
        {
            Game.DisableControlThisFrame(Control.LookLeftRight);
            Game.DisableControlThisFrame(Control.LookUpDown);
            Game.DisableControlThisFrame(Control.MoveLeftRight);
            Game.DisableControlThisFrame(Control.MoveUpDown);
            Game.DisableControlThisFrame(Control.Sprint);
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
