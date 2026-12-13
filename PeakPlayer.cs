using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// PEAK's local scout, as the Astra SDK's <see cref="PlayerInfo"/>. Reached by NAME
    /// (<see cref="Astra.Sdk.GameType"/>): this plugin never compiles against the game's own
    /// assemblies (verified against the installed game with <c>tools/check-game-members</c> in
    /// astra-bepinex).
    /// </summary>
    static class PeakPlayer
    {
        /// <summary>A standing scout's visible height (its big head, its hat) over the height of its
        /// <c>Head</c> point above the ground. Set by eye (the owner, 2026-12-02): at 1.1 the scout
        /// measured 1.46 units and she, sized to 0.95 of that, looked 1.5 times shorter than it.</summary>
        const float HeadToTop = 1.55f;

        static readonly GameType CharacterType = GameType.Find("Character");
        static readonly GameType CharacterDataType = GameType.Find("CharacterData");
        static readonly GameType CharacterRefsType = GameType.Find("CharacterRefs");

        static readonly Member<object> DataMember = CharacterType.Member<object>("data");
        static readonly Member<object> RefsMember = CharacterType.Member<object>("refs");
        static readonly Member<Animator> AnimatorMember = CharacterRefsType.Member<Animator>("animator");
        static readonly Member<Vector3> Head = CharacterType.Member<Vector3>("Head");
        static readonly Member<bool> Dead = CharacterDataType.Member<bool>("dead");
        static readonly Member<float> TargetHeadHeight = CharacterDataType.Member<float>("targetHeadHeight");
        static readonly Member<bool> IsGrounded = CharacterDataType.Member<bool>("isGrounded");
        static readonly Member<Vector3> GroundPos = CharacterDataType.Member<Vector3>("groundPos");
        static readonly Member<Vector3> LookDirectionFlat = CharacterDataType.Member<Vector3>("lookDirection_Flat");
        static readonly Member<bool> IsCrouching = CharacterDataType.Member<bool>("isCrouching");
        static readonly Member<bool> IsClimbing = CharacterDataType.Member<bool>("isClimbing");
        static readonly Member<bool> IsRopeClimbing = CharacterDataType.Member<bool>("isRopeClimbing");
        static readonly Member<bool> IsVineClimbing = CharacterDataType.Member<bool>("isVineClimbing");

        static readonly GameType AfflictionsType = GameType.Find("CharacterAfflictions");
        static readonly GameType MapHandlerType = GameType.Find("MapHandler");
        static readonly Member<object> AfflictionsMember = CharacterRefsType.Member<object>("afflictions");
        static readonly Member<float[]> Statuses = AfflictionsType.Member<float[]>("currentStatuses");
        static readonly Member<float> CurrentStamina = CharacterDataType.Member<float>("currentStamina");
        static readonly Member<float> ExtraStamina = CharacterDataType.Member<float>("extraStamina");
        static readonly Member<bool> PassedOut = CharacterDataType.Member<bool>("passedOut");
        static readonly Member<Vector3> CenterMember = CharacterType.Member<Vector3>("Center");
        static readonly Member<Vector3> ClimbPosMember = CharacterDataType.Member<Vector3>("climbPos");
        static readonly Member<Vector3> ClimbNormalMember = CharacterDataType.Member<Vector3>("climbNormal");
        static readonly Member<Component> HeldRopeMember = CharacterDataType.Member<Component>("heldRope");
        static readonly Member<float> RopePercentMember = CharacterDataType.Member<float>("ropePercent");
        static readonly Member<Component> HeldVineMember = CharacterDataType.Member<Component>("heldVine");
        static readonly Member<float> VinePercentMember = CharacterDataType.Member<float>("vinePercent");

        /// <summary>PEAK's afflictions, in its own order (<c>CharacterAfflictions.STATUSTYPE</c>).</summary>
        public enum Status { Injury, Hunger, Cold, Poison, Crab, Curse, Drowsy, Weight, Hot, Thorns, Spores, Web, Arrow, Petrify, FlyTrap }

        /// <summary>Your scout (PEAK's <c>Character.localCharacter</c>), or null.</summary>
        public static object LocalCharacter => CharacterType.Static<object>("localCharacter");

        static object Data => DataMember.Get(LocalCharacter);

        /// <summary>You are dead (a ghost), or there is no scout.</summary>
        public static bool IsDead
        {
            get
            {
                var d = Data;
                return d == null || Dead.Get(d);
            }
        }

        /// <summary>You are passed out (a friend could carry you).</summary>
        public static bool IsPassedOut => PassedOut.Get(Data);

        /// <summary>Your stamina, 0–1 of the whole bar (extra stamina above it counts too).</summary>
        public static float Stamina
        {
            get
            {
                var d = Data;
                return d == null ? 0 : CurrentStamina.Get(d) + ExtraStamina.Get(d);
            }
        }

        /// <summary>How much of the bar your afflictions leave you, 0–1 (PEAK's <c>GetMaxStamina</c>:
        /// 1 − the sum of them).</summary>
        public static float MaxStamina
        {
            get
            {
                var s = Statuses.Get(AfflictionsMember.Get(RefsMember.Get(LocalCharacter)));
                if (s == null) return 1;
                float sum = 0;
                foreach (var v in s) sum += v;
                return Mathf.Max(1 - sum, 0);
            }
        }

        /// <summary>How much of the bar one affliction takes, 0–1.</summary>
        public static float Affliction(Status which)
        {
            var s = Statuses.Get(AfflictionsMember.Get(RefsMember.Get(LocalCharacter)));
            int i = (int)which;
            return s != null && i < s.Length ? s[i] : 0;
        }

        /// <summary>Your scout's body centre (its torso).</summary>
        public static Vector3 Center => CenterMember.Get(LocalCharacter);

        /// <summary>On a wall: where your hands are on it, and which way it faces.</summary>
        public static bool OnWall(out Vector3 position, out Vector3 normal)
        {
            var d = Data;
            position = ClimbPosMember.Get(d);
            normal = ClimbNormalMember.Get(d);
            return d != null && IsClimbing.Get(d);
        }

        /// <summary>On a rope: the rope (PEAK's <c>Rope</c>) and how far up it you are, 0–1.</summary>
        public static Component OnRope(out float percent)
        {
            var d = Data;
            percent = RopePercentMember.Get(d);
            return d != null && IsRopeClimbing.Get(d) ? HeldRopeMember.Get(d) : null;
        }

        /// <summary>On a vine: the vine (PEAK's <c>JungleVine</c>) and how far along it you are, 0–1.</summary>
        public static Component OnVine(out float percent)
        {
            var d = Data;
            percent = VinePercentMember.Get(d);
            return d != null && IsVineClimbing.Get(d) ? HeldVineMember.Get(d) : null;
        }

        static readonly GameType ProgressType = GameType.Find("MountainProgressHandler");
        static readonly Member<System.Array> ProgressPoints = ProgressType.Member<System.Array>("progressPoints");
        static readonly Member<int> MaxProgress = ProgressType.Member<int>("maxProgressPointReached");

        /// <summary>How far up the mountain the run has come: the last of PEAK's progress points reached
        /// (<c>MountainProgressHandler.maxProgressPointReached</c>, -1 for none) and how many there are (the
        /// last is the peak).</summary>
        public static int Progress(out int points)
        {
            // Zorro's Singleton keeps it in _instance; its Instance getter looks one up when there is none.
            var h = ProgressType.Static<object>("_instance");
            var all = ProgressPoints.Get(h);
            points = all?.Length ?? 0;
            return h == null ? -1 : MaxProgress.Get(h, -1);
        }

        /// <summary>Your scout stands on something (not jumping, falling, climbing).</summary>
        public static bool Grounded => IsGrounded.Get(Data);

        static readonly System.Reflection.MethodInfo BiomeForSegment =
            Peak.Method(MapHandlerType, "GetBiomeForSegment", true, typeof(int));

        /// <summary>The biome of the mountain's part the run is in, as PEAK names it (<c>Biome.BiomeType</c>:
        /// Shore, Tropics, Roots, Alpine, Mesa, Volcano, Peak…), lowercased; null outside a run.</summary>
        public static string Biome
        {
            get
            {
                int s = Segment;
                if (s < 0) return null;
                var b = Peak.Call<object>(BiomeForSegment, null, null, s);
                return b == null ? null : b.ToString().ToLowerInvariant();
            }
        }

        /// <summary>The part of the mountain the run is in: PEAK's <c>Segment</c> (0 Beach, 1 Tropics,
        /// 2 Alpine, 3 Caldera, 4 TheKiln, 5 Peak, 6 Void), or -1 outside a run.</summary>
        public static int Segment
        {
            get
            {
                if (!MapHandlerType.Static<bool>("Exists")) return -1;
                var s = MapHandlerType.Static<object>("CurrentSegmentNumber");
                try { return s == null ? -1 : System.Convert.ToInt32(s); }
                catch { return -1; }
            }
        }

        // The tallest your scout has stood (head above the ground, standing): a scout lying down
        // (knocked out, fallen) is "grounded" and not crouching, and read 0.3 units tall, so she
        // shrank to a fifth; a standing scout also reads 1.8–2.0 from frame to frame (2026-12-02).
        static object tallestOf;
        static float tallest;

        /// <summary>Your scout, or null in the airport menu, while loading, or when you are dead (she
        /// then stays where she is).</summary>
        public static PlayerInfo? Locate()
        {
            var c = LocalCharacter;
            var root = c as Component;
            if (root == null) return null;
            var d = DataMember.Get(c);
            if (d == null || Dead.Get(d)) return null;
            // On the ground, PEAK knows the ground point; in the air or on a wall, the feet are a
            // head-height (of the pose of the moment) below the head.
            float thh = TargetHeadHeight.Get(d);
            float headHeight = thh > 0.1f ? thh : 1.6f;
            var head = Head.Get(c);
            bool grounded = IsGrounded.Get(d);
            var groundPos = GroundPos.Get(d);
            var feet = grounded ? groundPos : head + Vector3.down * headHeight;
            // The scout's height is its head above the GROUND it stands on (targetHeadHeight is above
            // the rig's root, which is not the feet).
            float standing = head.y - groundPos.y;
            bool climbing = Climbing;
            bool upright = grounded && !IsCrouching.Get(d) && !climbing && standing > 0.2f;
            if (!ReferenceEquals(c, tallestOf))
            {
                tallestOf = c;
                tallest = 0;
            }
            if (upright) tallest = Mathf.Max(tallest, standing);
            return new PlayerInfo
            {
                Feet = feet,
                Forward = LookDirectionFlat.Get(d),
                Root = root.gameObject,
                Grounded = grounded && !climbing,
                // PEAK's head height is the head of the pose of the moment (lower in a crouch,
                // different in a jump, at the ground lying down): the scout's height is the tallest
                // it has stood, reported only while it stands about that tall.
                Height = upright && standing > tallest * 0.75f ? tallest * HeadToTop : 0,
            };
        }

        /// <summary>Your scout's Animator (<c>Character.refs.animator</c>, on its <c>Scout</c> object), or
        /// null when there is no scout.</summary>
        public static Animator Animator
        {
            get
            {
                var c = LocalCharacter;
                if (c == null) return null;
                var refs = RefsMember.Get(c);
                return refs == null ? null : AnimatorMember.Get(refs);
            }
        }

        /// <summary>The scout's bones the game turns with the camera — held still in a capture, so the
        /// player's looking around is not in the clip.</summary>
        public static readonly string[] Still = { "AimJoint" };

        /// <summary>
        /// The scout's bones as VRM humanoid bones, by transform name under its Animator: the scouts
        /// are a Generic rig (no Unity Avatar), so the capture is told which bone is which. The
        /// pelvis-side bones (<c>Hip_L</c>/<c>Hip_R</c>) and the hand's <c>Hand_Upper_*</c> sit between
        /// mapped bones and are folded into them. <c>AimJoint</c> (between <c>Mid</c> and <c>Torso</c>)
        /// is the game's aim: it turns the upper body with where the player looks, so it is never a
        /// humanoid bone and is HELD STILL (<see cref="Still"/>). The scouts have no neck and no ring
        /// finger. The game's names are not symmetric for the thumbs (<c>Thumb_1_L</c>,
        /// <c>Thumb_R_1</c>).
        /// </summary>
        public static readonly Dictionary<string, string> Bones = new Dictionary<string, string>
        {
            ["hips"] = "Hip", ["spine"] = "Mid", ["chest"] = "Torso", ["head"] = "Head",
            ["leftUpperLeg"] = "Leg_L", ["leftLowerLeg"] = "Knee_L", ["leftFoot"] = "Foot_L", ["leftToes"] = "S_Toe_1_L",
            ["rightUpperLeg"] = "Leg_R", ["rightLowerLeg"] = "Knee_R", ["rightFoot"] = "Foot_R", ["rightToes"] = "S_Toe_1_R",
            ["leftShoulder"] = "S_Shoulder_L", ["leftUpperArm"] = "Arm_L", ["leftLowerArm"] = "Elbow_L", ["leftHand"] = "Hand_L",
            ["rightShoulder"] = "S_Shoulder_R", ["rightUpperArm"] = "Arm_R", ["rightLowerArm"] = "Elbow_R", ["rightHand"] = "Hand_R",
            ["leftThumbMetacarpal"] = "Thumb_1_L", ["leftThumbProximal"] = "Thumb_2_L", ["leftThumbDistal"] = "Thumb_3_L",
            ["leftIndexProximal"] = "Index_1_L", ["leftIndexIntermediate"] = "Index_2_L", ["leftIndexDistal"] = "Index_3_L",
            ["leftMiddleProximal"] = "Middle_1_L", ["leftMiddleIntermediate"] = "Middle_2_L", ["leftMiddleDistal"] = "Middle_3_L",
            ["leftLittleProximal"] = "Pinky_1_L", ["leftLittleIntermediate"] = "Pinky_2_L", ["leftLittleDistal"] = "Pinky_3_L",
            ["rightThumbMetacarpal"] = "Thumb_R_1", ["rightThumbProximal"] = "Thumb_R_2", ["rightThumbDistal"] = "Thumb_R_3",
            ["rightIndexProximal"] = "Index_1_R", ["rightIndexIntermediate"] = "Index_2_R", ["rightIndexDistal"] = "Index_3_R",
            ["rightMiddleProximal"] = "Middle_1_R", ["rightMiddleIntermediate"] = "Middle_2_R", ["rightMiddleDistal"] = "Middle_3_R",
            ["rightLittleProximal"] = "Pinky_1_R", ["rightLittleIntermediate"] = "Pinky_2_R", ["rightLittleDistal"] = "Pinky_3_R",
        };

        /// <summary>On a wall, a rope or a vine.</summary>
        public static bool Climbing
        {
            get
            {
                var c = LocalCharacter;
                if (c == null) return false;
                var d = DataMember.Get(c);
                if (d == null) return false;
                return IsClimbing.Get(d) || IsRopeClimbing.Get(d) || IsVineClimbing.Get(d);
            }
        }
    }
}
