using Astra.Sdk;
using BepInEx.Configuration;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// How she climbs PEAK with you. Every ordinary frame is the foundation's follower (walking the
    /// terrain, sliding along rocks, stepping up and down). This brain adds the mountain:
    /// <list type="bullet">
    /// <item>while you are on a wall, a rope or a vine, she CLIMBS after you along your own climb
    /// (<see cref="ClimbTrail"/>), a couple of metres below you, facing the rock, and climbs over the top
    /// where you got off;</item>
    /// <item>where there is no trail to climb (she is too far from where you started, or you are in
    /// the air above where she can walk), she waits where she stands, under gravity, looking at you;</item>
    /// <item>when you stand again higher (or lower) than she can walk, she LEAPS to a spot beside you:
    /// a real arc, airborne the whole way, so her animation set plays a jump, not a teleport. With no
    /// ground beside you, she waits instead of landing in you;</item>
    /// <item>sent for an item on the ground (<see cref="HerWork"/>), she walks to it, hopping over what is
    /// in the way, and stands by it until it is picked up.</item>
    /// </list>
    /// Only raw facts reach her animation set (her motion, <c>airborne</c>, <c>climbing</c>); what they
    /// look like is the set's business.
    /// </summary>
    sealed class MountainBrain : IBrain
    {
        /// <summary>A height gap she does not try to walk: she leaps it.</summary>
        const float LeapHeight = 2.5f;
        /// <summary>A leap is never longer than this (beyond, the follower's teleport is honest).</summary>
        const float LeapReach = 30f;

        /// <summary>How close "come" brings her, metres (flat).</summary>
        const float ArriveDistance = 1.6f;
        /// <summary>Her pace when she walks up to you on her own, metres a second.</summary>
        const float WalkSpeed = 2.4f;

        /// <summary>She takes up your climb only from this close to where it starts (flat metres), and
        /// within this much height of its foot.</summary>
        const float BoardReach = 5f, BoardHeight = 3f;

        readonly Orders orders;
        readonly HerWork work;
        readonly ClimbTrail trails;
        readonly ConfigEntry<float> handHeight, wallGap, behind, climbSpeed;
        Vector3 from, to;
        float leapTime, leapDuration, apex;
        bool leaping;

        // Her climb: the trail she is on and how far along it (metres), and her height (for where her
        // hands are above her feet).
        ClimbTrail.Trail on;
        float at, herHeight = 1.5f;

        /// <summary>She is on a wall, a rope or a vine (her animation set's <c>climbing</c>).</summary>
        public bool Climbing => on != null;

        /// <summary>How fast she climbs now, metres a second along the trail (<c>climb_speed</c>).</summary>
        public float ClimbSpeed { get; private set; }

        public MountainBrain(Orders orders, HerWork work, ClimbTrail trails, ConfigFile config)
        {
            this.orders = orders;
            this.work = work;
            this.trails = trails;
            handHeight = config.Bind("Climb", "HandHeight", 1.0f, "Where her hands are on the rock above her feet while she climbs, as a share of her height.");
            wallGap = config.Bind("Climb", "WallGap", 0.3f, "How far her body keeps off the rock while she climbs, metres.");
            behind = config.Bind("Climb", "Behind", 2.0f, "How far below you she climbs, metres along your climb.");
            climbSpeed = config.Bind("Climb", "Speed", 1.4f, "Her climbing pace, metres a second (twice that while she is far behind).");
        }

        public void Step(FrameContext f)
        {
            var her = f.Her;
            if (leaping)
            {
                Fly(f);
                return;
            }
            if (f.Player == null || !her.Placed)
            {
                f.Default.Step(f);
                return;
            }
            orders.Check(PeakPlayer.LocalCharacter);
            orders.HerPlaced = true;
            orders.HerPosition = her.Position;
            var player = f.Player.Value;
            if (player.Height > 0) herHeight = player.Height * 0.95f; // she is sized to 0.95 of your scout
            ClimbSpeed = 0;
            // Sent for an item: she goes for it before anything but a climb she is already on.
            if (on == null && work.Active)
            {
                Fetch(f);
                return;
            }
            // On your climb she finishes it (or leaves it when you fall): no order takes her off the rock.
            if (on != null || (PeakPlayer.Climbing && orders.Current != Orders.Mode.Stay && Board(her)))
            {
                Climb(f, player);
                return;
            }
            var gap = player.Feet - her.Position;
            float flat = new Vector3(gap.x, 0, gap.z).magnitude;

            // Her AI's orders (move): wait where she stands, or walk up to you. Following is the rest.
            if (orders.Current == Orders.Mode.Stay)
            {
                f.Hold(player.Feet);
                return;
            }
            if (orders.Current == Orders.Mode.Come && Mathf.Abs(gap.y) <= LeapHeight)
            {
                if (orders.ComeExpired || WalkUp(f, player)) orders.Arrived();
                return;
            }

            // On a wall, a rope or a vine — or in the air above/below where she can walk (a jump off
            // the top, the moment between letting go of a wall and touching ground): she WAITS where
            // she stands, under gravity, looking at you. The follower would otherwise teleport her.
            bool beyondWalking = Mathf.Abs(gap.y) > LeapHeight;
            if (PeakPlayer.Climbing || (!player.Grounded && beyondWalking))
            {
                f.Hold(player.Feet);
                return;
            }
            if (player.Grounded && beyondWalking && flat < LeapReach)
            {
                // Leap to a spot beside you; with no ground beside you (a pinnacle, a narrow ledge)
                // she waits rather than land in you.
                if (f.TrySpotNear(player.Feet, player.Forward, f.Follow.KeepDistance, out var spot)) Leap(her, spot);
                else f.Hold(player.Feet);
                return;
            }
            f.Default.Step(f);
        }

        void Leap(Her her, Vector3 target)
        {
            from = her.Position;
            to = target;
            float distance = Vector3.Distance(from, to);
            leapDuration = Mathf.Clamp(0.45f + distance * 0.06f, 0.6f, 1.6f);
            // The arc clears the higher end by a metre: up a cliff it rises above the top, down it hops.
            apex = Mathf.Max(from.y, to.y) + 1f;
            leapTime = 0;
            leaping = true;
            her.Airborne = true;
        }

        void Fly(FrameContext f)
        {
            var her = f.Her;
            leapTime += f.DeltaTime;
            float t = Mathf.Clamp01(leapTime / leapDuration);
            var flat = Vector3.Lerp(from, to, t);
            // A parabola through from.y (t=0), apex, to.y (t=1): two halves, each a quadratic ease.
            float y = t < 0.5f
                ? Mathf.Lerp(from.y, apex, 1 - (1 - 2 * t) * (1 - 2 * t))
                : Mathf.Lerp(apex, to.y, (2 * t - 1) * (2 * t - 1));
            her.Position = new Vector3(flat.x, y, flat.z);
            her.Airborne = t < 1;
            Face(her, to - from, f.DeltaTime * 3);
            if (t >= 1) leaping = false;
        }

        /// <summary>Take up your climb when she stands near where it starts and you are well up it.</summary>
        bool Board(Her her)
        {
            var t = trails.Latest;
            if (t == null || !t.Open || t.Points.Count < 2 || t.Length < behind.Value + 0.5f) return false;
            var foot = Feet(t, 0);
            var d = foot - her.Position;
            if (new Vector3(d.x, 0, d.z).magnitude > BoardReach || Mathf.Abs(d.y) > BoardHeight) return false;
            on = t;
            at = 0;
            return true;
        }

        /// <summary>A frame on the rock: up your trail to a couple of metres below you, or to its end and
        /// over the top where you got off. You falling (standing well below her, off the rock) takes her
        /// off it to you.</summary>
        void Climb(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            if (!trails.Holds(on) || on.Points.Count < 2)
            {
                Off(f, player);
                return;
            }
            // You let go and stand below where your hands last were: a fall or a jump down, not the top
            // (ClimbTrail's own test for where you got off). She comes down to you instead of finishing it.
            if (!on.Open && on.Exit == null && !PeakPlayer.Climbing && player.Grounded
                && player.Feet.y <= Hands(on, on.Length).y - ClimbTrail.TopBelowHands)
            {
                Off(f, player);
                return;
            }
            float target = on.Open ? Mathf.Max(0, on.Length - behind.Value) : on.Length;
            float pace = climbSpeed.Value * (target - at > 4f ? 2f : 1f);
            float was = at;
            at = Mathf.MoveTowards(at, target, pace * f.DeltaTime);
            ClimbSpeed = f.DeltaTime > 0 ? Mathf.Abs(at - was) / f.DeltaTime : 0;
            var feet = Feet(on, at);
            // Where her hands go, off the rock by the same gap. Under an overhang that is further OUT
            // than her feet: then all of her moves out, so the rock above her stays outside her head
            // and chest (2026-12-11: hands on the rock tipped her into it; leaning her along an
            // overhang laid her out flat in the air instead). A climber's body stays nearly upright.
            var hands = Hands(on, at) + Normal(on, at) * wallGap.Value;
            var outward = Normal(on, at);
            outward.y = 0;
            if (outward.sqrMagnitude > 1e-4f)
            {
                outward.Normalize();
                float over = Vector3.Dot(hands - feet, outward);
                if (over > 0) feet += outward * over;
            }
            her.Position = feet;
            her.Airborne = false;
            // Up from her feet toward her hands, no more than MaxLean off upright; facing into the rock.
            var up = hands - feet;
            up = up.sqrMagnitude > 1e-4f ? Vector3.RotateTowards(Vector3.up, up.normalized, MaxLean * Mathf.Deg2Rad, 0) : Vector3.up;
            her.Up = Vector3.Slerp(her.Up ?? Vector3.up, up, Mathf.Clamp01(f.DeltaTime * 4));
            var normal = Normal(on, at);
            var face = Vector3.ProjectOnPlane(-normal, her.Up.Value);
            if (normal.sqrMagnitude < 1e-4f || face.sqrMagnitude < 1e-4f) face = Vector3.ProjectOnPlane(player.Forward, her.Up.Value);
            Face(her, face, f.DeltaTime * 2);
            if (!on.Open && at >= on.Length - 0.02f)
            {
                // The top: over the edge where you got off (a short arc, and her animation set's
                // climb_up), else down to you.
                var exit = on.Exit;
                on = null;
                her.Up = null;
                if (exit.HasValue)
                {
                    f.Cues.Trigger("climb_up");
                    Leap(her, exit.Value);
                }
                else Off(f, player);
            }
        }

        /// <summary>Off the rock: a leap to a spot beside you, or the follower.</summary>
        void Off(FrameContext f, PlayerInfo player)
        {
            on = null;
            f.Her.Up = null;
            if (player.Grounded && f.TrySpotNear(player.Feet, player.Forward, f.Follow.KeepDistance, out var spot)) Leap(f.Her, spot);
            else f.Hold(player.Feet);
        }

        /// <summary>Her feet when her hands are <paramref name="along"/> metres up the trail: where your hands
        /// were her reach further down it — on the rock's own face, so a slope that leans back does not swallow
        /// her as a point straight below would — off the rock by the gap. Below the trail's first point,
        /// straight down from it.</summary>
        Vector3 Feet(ClimbTrail.Trail t, float along)
        {
            float back = along - herHeight * handHeight.Value;
            var foot = back >= 0 ? Hands(t, back) : Hands(t, 0) + Vector3.up * back;
            return foot + Normal(t, Mathf.Max(0, back)) * wallGap.Value;
        }

        /// <summary>How far off upright she leans on a slope, degrees.</summary>
        const float MaxLean = 15f;

        static Vector3 Hands(ClimbTrail.Trail t, float along)
        {
            int i = Index(t, along);
            if (i >= t.Points.Count - 1) return t.Points[t.Points.Count - 1].Now();
            float span = t.Along[i + 1] - t.Along[i];
            float k = span > 1e-4f ? (along - t.Along[i]) / span : 0;
            return Vector3.Lerp(t.Points[i].Now(), t.Points[i + 1].Now(), k);
        }

        /// <summary>Which way the rock faces there (a rope or vine: none).</summary>
        static Vector3 Normal(ClimbTrail.Trail t, float along)
        {
            int i = Index(t, along);
            var n = t.Points[Mathf.Min(i, t.Points.Count - 1)].Normal;
            return n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.zero;
        }

        /// <summary>The trail point at or before <paramref name="along"/> metres.</summary>
        static int Index(ClimbTrail.Trail t, float along)
        {
            int lo = 0, hi = t.Along.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (t.Along[mid] <= along) lo = mid;
                else hi = mid - 1;
            }
            return lo;
        }

        /// <summary>One step toward you; true once she is there, or can go no closer on foot (a wall, a
        /// drop). Beyond the follower's start distance the follower walks her (it keeps to the ground).</summary>
        static bool WalkUp(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            var to = player.Feet - her.Position;
            to.y = 0;
            float dist = to.magnitude;
            if (dist <= ArriveDistance) return true;
            if (dist > f.Follow.FollowStart)
            {
                f.Default.Step(f);
                return false;
            }
            var dir = to / dist;
            float step = Mathf.Min(dist - ArriveDistance + 0.05f, WalkSpeed * f.DeltaTime);
            if (f.Raycast(her.Position + Vector3.up * 0.5f, dir, step + 0.3f, out _) ||
                f.Raycast(her.Position + Vector3.up * 1.2f, dir, step + 0.3f, out _))
                return true;
            var next = her.Position + dir * step;
            if (!f.GroundBelow(next + Vector3.up, 2.5f, out var hit)) return true;
            her.Position = hit.point;
            her.Airborne = false;
            Face(her, dir, f.DeltaTime);
            return false;
        }

        /// <summary>A frame of going for an item: a step toward it, a hop over what is in the way, or standing by
        /// it once within reach (<see cref="HerWork.Arrived"/>) until it is picked up.</summary>
        void Fetch(FrameContext f)
        {
            var her = f.Her;
            var target = work.TargetAt;
            var to = target - her.Position;
            float rise = to.y;
            to.y = 0;
            float dist = to.magnitude;
            if (work.Arrived || (dist <= HerWork.PickDistance && Mathf.Abs(rise) <= 1.5f))
            {
                work.Arrived = true;
                f.Hold(target);
                return;
            }
            if (work.Blocked)
            {
                f.Hold(target);
                return;
            }
            var dir = to / Mathf.Max(dist, 1e-4f);
            float step = Mathf.Min(dist - HerWork.PickDistance + 0.05f, WalkSpeed * f.DeltaTime);
            bool wall = f.Raycast(her.Position + Vector3.up * 0.5f, dir, step + 0.3f, out _) ||
                        f.Raycast(her.Position + Vector3.up * 1.2f, dir, step + 0.3f, out _);
            if (!wall && Mathf.Abs(rise) <= LeapHeight && f.GroundBelow(her.Position + dir * step + Vector3.up, 2.5f, out var hit))
            {
                her.Position = hit.point;
                her.Airborne = false;
                Face(her, dir, f.DeltaTime);
                return;
            }
            // A rock, a bush, a drop or a step up in the way: a hop to beside the item, as she leaps after you.
            if (dist < LeapReach && f.TrySpotNear(target, -dir, HerWork.PickDistance * 0.7f, out var spot))
            {
                Leap(her, spot);
                return;
            }
            work.Blocked = true;
            f.Hold(target);
        }

        static void Face(Her her, Vector3 toward, float dt)
        {
            toward.y = 0;
            if (toward.sqrMagnitude < 1e-4f) return;
            her.Facing = Vector3.RotateTowards(her.Facing, toward.normalized, 4.7f * dt, 0f);
        }
    }
}
