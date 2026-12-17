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
    /// (<see cref="ClimbTrail"/>), a couple of metres below you, her body along the rock's face and kept out of
    /// it, and climbs over the edge (her set's climb_up, moved by the curves it was posed for) onto ground she can
    /// stand on;</item>
    /// <item>where there is no trail to climb (she is too far from where you started, or you are in
    /// the air above where she can walk), she waits where she stands, under gravity, looking at you;</item>
    /// <item>when you stand again higher (or lower) than she can walk, she LEAPS to a spot beside you:
    /// a real arc, airborne the whole way, so her animation set plays a jump, not a teleport — an arc
    /// her body clears (higher, or to another spot beside you, if the rock is in the way; with none,
    /// the follower takes her: a walk, a fall, or its honest teleport). With no ground beside you, she
    /// waits instead of landing in you;</item>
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

        // Her own walks (to your climb's foot, up to you, to an item) go by the foundation's Gait, as its follower
        // does: she sets off, turns and stops as a person, not at WalkSpeed from her first step, and never past her
        // run (Gait.Top). walkedNow: a walk of hers moved her this frame; walkedLast: the frame before, so a walk that
        // takes over from another of hers keeps her gait. A walk that starts after something else moved her (the
        // follower, a leap) starts in the stride she is in (Gait.Moving).
        Gait gait;
        bool walkedNow, walkedLast;

        /// <summary>She takes up your climb only from this close to where it starts (flat metres), and
        /// within this much height of its foot.</summary>
        const float BoardReach = 5f, BoardHeight = 3f;

        readonly Orders orders;
        readonly HerWork work;
        readonly ClimbTrail trails;
        readonly ConfigEntry<float> handHeight, wallGap, behind, climbSpeed;
        // A line in the game's log for each turn of her climb (on, over the top, off), so a report of how she
        // climbed can be read back; a few lines a climb, never one a frame.
        readonly System.Action<string> note;
        float pushedMost, liftedMost;
        Vector3 from, to;
        float leapTime, leapDuration, apex;
        bool leaping;

        /// <summary>Over the edge at the top of a climb, seconds: the pack's own climb_up clip (pk_climb_over,
        /// tools/make-climb-clip.py OVER_TIME) at rate 1.</summary>
        const float MantleTime = 1.6f;
        bool mantling;
        float mantleTime;

        // How far all of her is pushed off the rock now beyond the trail's own gap, and how far her feet are, her hands
        // kept where they hold (OffRock); each eased back when less is needed.
        float pushed, lifted;

        // Her climb: the trail she is on and how far along it (metres), and her height (for where her
        // hands are above her feet).
        ClimbTrail.Trail on;
        float at, herHeight = 1.5f;
        /// <summary>How long she has held on at the end of a climb you left, seconds.</summary>
        float hung;

        /// <summary>She is on a wall, a rope or a vine (her animation set's <c>climbing</c>).</summary>
        public bool Climbing => on != null;

        /// <summary>How fast she climbs now, metres a second along the trail (<c>climb_speed</c>).</summary>
        public float ClimbSpeed { get; private set; }

        public MountainBrain(Orders orders, HerWork work, ClimbTrail trails, ConfigFile config, System.Action<string> note = null)
        {
            this.note = note;
            this.orders = orders;
            this.work = work;
            this.trails = trails;
            handHeight = config.Bind("Climb", "HandHeight", 1.0f, "Where her hands are on the rock above her feet while she climbs, as a share of her height.");
            wallGap = config.Bind("Climb", "WallGap", 0.3f, "How far her body keeps off the rock while she climbs, metres.");
            behind = config.Bind("Climb", "Behind", 2.0f, "How far below you she climbs, metres along your climb.");
            climbSpeed = config.Bind("Climb", "Speed", 1.4f, "Her climbing pace, metres a second (1.3 times that while she is far behind).");
        }

        public void Step(FrameContext f)
        {
            var her = f.Her;
            ClimbSpeed = 0;
            walkedLast = walkedNow;
            walkedNow = false;
            if (f.Player == null || !her.Placed)
            {
                // No scout (a loading screen, a new scene): a leap or a climb-over of the old one ends here.
                if (mantling || leaping)
                {
                    mantling = leaping = false;
                    her.Up = null;
                    her.Facing = Level(her.Facing);
                }
                f.Default.Step(f);
                return;
            }
            if (mantling)
            {
                Mantle(f);
                return;
            }
            if (leaping)
            {
                Fly(f);
                return;
            }
            orders.Check(PeakPlayer.LocalCharacter);
            orders.HerPlaced = true;
            orders.HerPosition = her.Position;
            var player = f.Player.Value;
            if (player.Height > 0) herHeight = player.Height * 0.95f; // she is sized to 0.95 of your scout
            // Sent for an item: she goes for it before anything but a climb she is already on.
            if (on == null && work.Active)
            {
                Fetch(f);
                return;
            }
            // On your climb she finishes it (or leaves it when you fall): no order takes her off the rock.
            var take = on == null && orders.Current != Orders.Mode.Stay ? ClimbToTake(her, player) : null;
            if (on != null || (take != null && Board(her, take)))
            {
                Climb(f, player);
                return;
            }
            // Your climb starts further off than she takes it up from: she walks to its foot first. She stood where she
            // was until you were up, then leapt or vanished up to you (2026-12-13).
            if (take != null && Approach(f, take)) return;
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
                if (!SpotNear(f, player.Feet, player.Forward, f.Follow.KeepDistance, out var spot)) f.Hold(player.Feet);
                else if (!LeapClear(f, spot)) f.Default.Step(f); // only through the rock: the follower's way down
                return;
            }
            f.Default.Step(f);
            AirDiag(f);
        }

        /// <summary>The measurement only (<see cref="Probe.On"/>).</summary>
        public System.Func<bool> Diagnose;
        int airFrames;
        float airNext;

        /// <summary>
        /// The measurement only: while the foundation's follower has her in the air, what its own ground ray sees under
        /// her (Follower.Ground: from her feet + 0.45 m down 1.05 m, the integration's ground layers) and the same ray
        /// from 1.5 m up. For the "in the air 3 s" teleport after a stroll on a rock top (2026-12-12), which the
        /// foundation's rule decides: the ray starts inside the rock, or meets a face steeper than it stands on, or
        /// she is still rising. Every frame for the first ten, then four a second, at most 40 lines a fall.
        /// </summary>
        void AirDiag(FrameContext f)
        {
            if (Diagnose == null || !Diagnose()) return;
            var her = f.Her;
            if (!her.Airborne)
            {
                airFrames = 0;
                return;
            }
            airFrames++;
            if (airFrames > 40 || (airFrames > 10 && Time.time < airNext)) return;
            airNext = Time.time + 0.25f;
            var p = her.Position;
            note?.Invoke($"[air] frame {airFrames}: her feet {p.ToString("F2")}; from +0.45 m: {Ray(f, p, 0.45f, 1.05f)}; from +1.5 m: {Ray(f, p, 1.5f, 2.1f)}");
        }

        static string Ray(FrameContext f, Vector3 at, float up, float reach) =>
            f.Raycast(at + Vector3.up * up, Vector3.down, reach, out var h)
                ? $"'{h.collider.name}' in '{(h.collider.transform.parent != null ? h.collider.transform.parent.name : "-")}' (layer {LayerMask.LayerToName(h.collider.gameObject.layer)}) y {h.point.y:F2} normal.y {h.normal.y:F2} {h.distance:F2} m down"
                : "nothing";

        /// <summary>
        /// A leap to <paramref name="target"/>, on an arc her body clears: a metre over the higher end first (up a cliff
        /// it rises above the top, down it hops), then higher. Jumping down after you she went through the rock on a
        /// straight-line arc (2026-12-12): the rock between her and you was never asked. False, and no leap, when
        /// every arc meets rock; the last answer is kept for <see cref="LeapRetry"/> s, so a blocked leap is not
        /// asked again every frame.
        /// </summary>
        bool LeapClear(FrameContext f, Vector3 target)
        {
            var her = f.Her;
            if (Time.time < leapBlockedUntil && (target - leapBlockedAt).sqrMagnitude < 1f) return false;
            foreach (float over in ApexOver)
            {
                float top = Mathf.Max(her.Position.y, target.y) + over;
                if (!ArcClear(f, her.Position, target, top)) continue;
                from = her.Position;
                to = target;
                float distance = Vector3.Distance(from, to);
                leapDuration = Mathf.Clamp(0.45f + distance * 0.06f + (over - 1f) * 0.12f, 0.6f, 1.9f);
                apex = top;
                leapTime = 0;
                leaping = true;
                her.Airborne = true;
                return true;
            }
            leapBlockedUntil = Time.time + LeapRetry;
            leapBlockedAt = target;
            Note($"no clear leap to {target.ToString("F1")} ({Vector3.Distance(her.Position, target):0.0} m): the rock is in the way of every arc");
            return false;
        }

        /// <summary>How far over the higher end an arc may go, metres, lowest first.</summary>
        static readonly float[] ApexOver = { 1f, 2.5f, 4f };
        /// <summary>How long a leap found blocked is not asked again (to the same spot), seconds.</summary>
        const float LeapRetry = 0.5f;
        float leapBlockedUntil;
        Vector3 leapBlockedAt;

        /// <summary>The arc <see cref="Fly"/> takes, as her body sweeps it: a capsule from her knees to her head, swept
        /// along it in <see cref="ArcSteps"/> pieces. The first piece starts and the last ends a little above her feet,
        /// so the ground she leaves and the ground she lands on are not "in the way".</summary>
        bool ArcClear(FrameContext f, Vector3 a, Vector3 b, float top)
        {
            float low = 0.5f, high = Mathf.Max(low + 0.1f, herHeight - 0.4f);
            var was = ArcAt(a, b, top, 0);
            for (int i = 1; i <= ArcSteps; i++)
            {
                var next = ArcAt(a, b, top, (float)i / ArcSteps);
                var d = next - was;
                float len = d.magnitude;
                if (len > 1e-4f && f.CapsuleCast(was + Vector3.up * low, was + Vector3.up * high, ArcRadius, d / len, len, out _))
                    return false;
                was = next;
            }
            return true;
        }

        const int ArcSteps = 12;
        /// <summary>Her body's half-width for <see cref="ArcClear"/>, metres.</summary>
        const float ArcRadius = 0.25f;

        /// <summary>Where <see cref="Fly"/> has her at <paramref name="t"/> (0..1) of a leap from a to b over
        /// <paramref name="top"/>: the flat line, and a parabola through a.y, top, b.y in two halves.</summary>
        static Vector3 ArcAt(Vector3 a, Vector3 b, float top, float t)
        {
            var flat = Vector3.Lerp(a, b, t);
            float y = t < 0.5f
                ? Mathf.Lerp(a.y, top, 1 - (1 - 2 * t) * (1 - 2 * t))
                : Mathf.Lerp(top, b.y, (2 * t - 1) * (2 * t - 1));
            return new Vector3(flat.x, y, flat.z);
        }

        /// <summary>A spot beside <paramref name="feet"/> she can leap to clear of the rock: the foundation's
        /// first spot (<see cref="FrameContext.TrySpotNear"/>), else its first from three other sides — on a
        /// ledge the spot in front may be one the rock hides from her.</summary>
        bool SpotNear(FrameContext f, Vector3 feet, Vector3 forward, float distance, out Vector3 spot)
        {
            forward.y = 0;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            bool any = false;
            spot = feet;
            for (int i = 0; i < 4; i++)
            {
                var dir = Quaternion.AngleAxis(90f * i, Vector3.up) * forward;
                if (!f.TrySpotNear(feet, dir, distance, out var s)) continue;
                if (!any)
                {
                    spot = s;
                    any = true;
                }
                float top = Mathf.Max(f.Her.Position.y, s.y) + ApexOver[0];
                if (ArcClear(f, f.Her.Position, s, top))
                {
                    spot = s;
                    return true;
                }
            }
            return any;
        }

        void Fly(FrameContext f)
        {
            var her = f.Her;
            leapTime += f.DeltaTime;
            float t = Mathf.Clamp01(leapTime / leapDuration);
            // A parabola through from.y (t=0), apex, to.y (t=1): two halves, each a quadratic ease.
            her.Position = ArcAt(from, to, apex, t);
            her.Airborne = t < 1;
            Face(her, to - from, f.DeltaTime * 3);
            if (t >= 1) leaping = false;
        }

        /// <summary>The climb she may take up: yours while you are on it; or, once you got off over its top and stand
        /// near there, the whole of it, while she is still below its top and has not climbed it yet.</summary>
        ClimbTrail.Trail ClimbToTake(Her her, PlayerInfo player)
        {
            var t = trails.Latest;
            if (t == null || ReferenceEquals(t, climbed) || !Climbable(t)) return null;
            if (t.Open) return PeakPlayer.Climbing ? t : null;
            if (t.Exit.HasValue && player.Grounded && !PeakPlayer.Climbing && Vector3.Distance(player.Feet, t.Exit.Value) < TakeAfterTop
                && her.Position.y < t.Exit.Value.y - 1f)
                return t;
            return null;
        }

        /// <summary>A climb UP, long enough to follow: her feet are where your hands were her reach back along it, which
        /// on a climb down is above her hands. Down a wall she waits at the top and leaps down to you when you stand.</summary>
        bool Climbable(ClimbTrail.Trail t) =>
            t.Points.Count >= 2 && t.Length >= behind.Value + 0.5f
            && t.Points[t.Points.Count - 1].Now().y - t.Points[0].Now().y >= behind.Value;

        /// <summary>The climb she finished last: she does not take it up again from the top.</summary>
        ClimbTrail.Trail climbed;
        /// <summary>The climb whose foot she is walking to (one note a climb).</summary>
        ClimbTrail.Trail approaching;
        /// <summary>How near where you got off over the top you stand for her to take up the whole climb, metres; how far
        /// off (flat) and how far above or below her a climb's foot may be for her to walk to it.</summary>
        const float TakeAfterTop = 8f, ApproachReach = 20f, ApproachHeight = 4f;

        /// <summary>A step toward the foot of <paramref name="t"/>, on the ground; false (nothing done) when it is too
        /// far, or a wall or a drop is in the way — then she does as before (waits, or the follower).</summary>
        bool Approach(FrameContext f, ClimbTrail.Trail t)
        {
            var her = f.Her;
            var to = Feet(t, 0) - her.Position;
            float rise = to.y;
            to.y = 0;
            float dist = to.magnitude;
            if (dist > ApproachReach || Mathf.Abs(rise) > ApproachHeight || dist < 1e-3f) return false;
            var dir = to / dist;
            var step = WalkStep(f, Feet(t, 0));
            if (Walled(f, her, step, dir) ||
                !f.GroundBelow(her.Position + step + Vector3.up, 2.5f, out var hit) || Mathf.Abs(hit.point.y - her.Position.y) > 0.6f)
            {
                gait.Stop();
                return false;
            }
            if (!ReferenceEquals(approaching, t))
            {
                approaching = t;
                Note($"she walks to the foot of your climb, {dist:0.0} m off");
            }
            her.Position = hit.point;
            her.Airborne = false;
            FaceWalk(her, dir, f.DeltaTime);
            return true;
        }

        /// <summary>Take up <paramref name="t"/> when she stands near where it starts.</summary>
        bool Board(Her her, ClimbTrail.Trail t)
        {
            var foot = Feet(t, 0);
            var d = foot - her.Position;
            if (new Vector3(d.x, 0, d.z).magnitude > BoardReach || Mathf.Abs(d.y) > BoardHeight) return false;
            on = t;
            hung = 0;
            at = 0;
            pushed = pushedMost = lifted = liftedMost = 0;
            Note($"she takes up your climb: {t.Points.Count} points, {t.Length:0.0} m so far, its foot {new Vector3(d.x, 0, d.z).magnitude:0.0} m from her");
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
                Note("your climb is gone (a new one, or the level changed): she comes to you");
                Off(f, player);
                return;
            }
            // You let go and stand below where your hands last were: a fall or a jump down, not the top
            // (ClimbTrail's own test for where you got off). She comes down to you instead of finishing it.
            if (!on.Open && on.Exit == null && !PeakPlayer.Climbing && player.Grounded
                && player.Feet.y <= Hands(on, on.Length).y - ClimbTrail.TopBelowHands)
            {
                Note($"you let go below your hands ({at:0.0} of {on.Length:0.0} m up): she comes down to you");
                Off(f, player);
                return;
            }
            float target = on.Open ? Mathf.Max(0, on.Length - behind.Value) : on.Length;
            // Far behind she hurries, but no faster than her climb keeps step with (the pack plays it up to ×3), and
            // never past her run (Gait.Top), whatever the Climb Speed setting says.
            float pace = Mathf.Min(climbSpeed.Value * (target - at > 4f ? 1.3f : 1f), Gait.Top);
            float was = at;
            at = Mathf.MoveTowards(at, target, pace * f.DeltaTime);
            ClimbSpeed = f.DeltaTime > 0 ? Mathf.Abs(at - was) / f.DeltaTime : 0;
            var feet = Feet(on, at);
            var normal = Normal(on, at);
            // Where her hands go, off the rock by the same gap. Under an overhang that is further OUT
            // than her feet: then all of her moves out, so the rock above her stays outside her head
            // and chest (2026-12-11: hands on the rock tipped her into it; leaning her along an
            // overhang laid her out flat in the air instead).
            var hands = Hands(on, at) + normal * wallGap.Value;
            var outward = normal;
            outward.y = 0;
            if (outward.sqrMagnitude > 1e-4f)
            {
                outward.Normalize();
                float over = Vector3.Dot(hands - feet, outward);
                if (over > 0) feet += outward * over;
            }
            // Her body along the rock's face, as a climber's (and a big game's climber, turned to the surface, not to
            // the way it goes): upright on a wall, leaning in on a slab, a little back under a lip. Upright on every
            // slope she stood off a slab at an angle, pushed out of it by up to a metre (2026-12-13).
            var up = ToHands(BodyUp(Vector3.Lerp(normal, Normal(on, Mathf.Max(0, at - herHeight * handHeight.Value)), 0.5f), hands - feet), feet, hands, normal);
            feet = OffRock(f, feet, normal, up, out up);
            her.Position = feet;
            her.Airborne = false;
            her.Up = Vector3.Slerp(her.Up ?? Vector3.up, up, Mathf.Clamp01(f.DeltaTime * 4));
            var face = Vector3.ProjectOnPlane(-normal, her.Up.Value);
            if (normal.sqrMagnitude < 1e-4f || face.sqrMagnitude < 1e-4f) face = Vector3.ProjectOnPlane(player.Forward, her.Up.Value);
            FaceAlong(her, face, f.DeltaTime * 5); // turned to the rock at once, not climbing it sideways for a second
            if (!on.Open && at >= on.Length - 0.02f)
            {
                // The top: over the edge (her animation set's climb_up plays while she is moved by the same curves it was
                // posed for), else down to you. She lands only where she can stand: on a top steeper than that the
                // follower takes her for falling and teleports her after 3 s (2026-12-12).
                var exit = on.Exit;
                var into = -Normal(on, at);
                var edge = Hands(on, on.Length);
                // You got off somewhere else (you slipped, or slid down with no stamina left, and went up another
                // way). Standing at the height of her edge or above it: over it, if there is ground just over it.
                // Still on the rock: she holds on where you let go a while, for your next grab back on her climb
                // (ClimbTrail goes on with it from there), not leap or vanish up to you (2026-12-13).
                if (!exit.HasValue)
                {
                    if (player.Grounded && !PeakPlayer.Climbing && player.Feet.y > edge.y - ClimbTrail.TopBelowHands
                        && JustOver(f, edge, into, out var top))
                        exit = top;
                    else if (PeakPlayer.Climbing && (hung += f.DeltaTime) < HangFor)
                        return;
                }
                hung = 0;
                var trail = on;
                climbed = trail;
                on = null;
                if (exit.HasValue && OverEdge(f, edge, exit.Value, into, out var land))
                {
                    var over = land - her.Position;
                    over.y = 0;
                    if (over.magnitude > MantleReach)
                    {
                        Note($"at the top: ground {over.magnitude:0.0} m on from the edge, she leaps there (off the rock: all of her at most {pushedMost:0.00} m, her feet at most {liftedMost:0.00} m)");
                        // nothing to stand on just over the edge, and where you got off is further: a leap there
                        if (!LeapClear(f, land)) Off(f, player);
                        return;
                    }
                    Note($"over the edge: from {her.Position.ToString("F1")} up {land.y - her.Position.y:0.0} m and {over.magnitude:0.0} m on, onto ground {Vector3.Distance(land, exit.Value):0.0} m from where you got off (off the rock: all of her at most {pushedMost:0.00} m, her feet at most {liftedMost:0.00} m)");
                    f.Cues.Trigger("climb_up");
                    from = her.Position;
                    to = land;
                    mantleTime = 0;
                    mantling = true;
                }
                else
                {
                    her.Up = null;
                    Note(exit.HasValue ? $"at the top: no ground she can stand on within {MantleSpot} m of where you got off, she comes to you" : $"at the end of your climb: you did not get off over it ({(PeakPlayer.Climbing ? $"still climbing after {HangFor:0} s" : "no ground just over it")}), she comes to you");
                    Off(f, player);
                }
            }
        }

        void Note(string what) => note?.Invoke("[climb] " + what);

        /// <summary>Where she stands at the top: just over the edge (<see cref="OverInto"/> on from where your hands last
        /// held), where her climb_up clip ends standing, when that is ground she can stand on near the edge's height;
        /// else where you got off (facing up as the follower wants it), else a spot near that, further over the top
        /// first. From there the follower walks her on to you.</summary>
        static bool OverEdge(FrameContext f, Vector3 edge, Vector3 exit, Vector3 into, out Vector3 land)
        {
            into.y = 0;
            if (into.sqrMagnitude < 1e-4f) into = exit - edge;
            if (JustOver(f, edge, into, out land)) return true;
            if (f.GroundBelow(exit + Vector3.up, 2f, out var hit))
            {
                land = hit.point;
                return true;
            }
            return f.TrySpotNear(exit, into.sqrMagnitude > 1e-4f ? into : Vector3.forward, MantleSpot, out land);
        }

        /// <summary>Ground just over <paramref name="edge"/> (<see cref="OverInto"/> on, <paramref name="into"/> the
        /// rock), near the edge's own height: where her climb over ends standing.</summary>
        static bool JustOver(FrameContext f, Vector3 edge, Vector3 into, out Vector3 land)
        {
            land = default;
            into.y = 0;
            if (into.sqrMagnitude < 1e-4f || !f.GroundBelow(edge + into.normalized * OverInto + Vector3.up, 2f, out var near)
                || Mathf.Abs(near.point.y - edge.y) >= 0.8f)
                return false;
            land = near.point;
            return true;
        }

        /// <summary>How long she holds on where you let go while you are still on the rock, seconds.</summary>
        const float HangFor = 8f;

        /// <summary>How far from where you got off she looks for ground to stand on, metres; how far from the edge
        /// that may be and still be climbed over (further, she leaps); how far past the edge her climb over ends.</summary>
        const float MantleSpot = 0.8f, MantleReach = 2.5f, OverInto = 0.5f;

        /// <summary>How her climb_up clip moves her over the edge, u = its time from 0 to 1: up by MantleRise(u) of
        /// the height to the top, on by MantleOver(u) of the way onto it. The same curves posed the clip
        /// (tools/make-climb-clip.py: rise(), over(), RISE_END 0.8, OVER_START 0.4): change both together.</summary>
        static float MantleRise(float u) => Mathf.SmoothStep(0, 1, u / 0.8f);
        static float MantleOver(float u) => Mathf.SmoothStep(0, 1, (u - 0.4f) / 0.6f);

        /// <summary>A frame over the edge: moved by the clip's own curves, stretched from where she hung to where she
        /// stands on the top, so what holds the rock in the clip stays on it; straightening up, never in the air.</summary>
        void Mantle(FrameContext f)
        {
            var her = f.Her;
            mantleTime += f.DeltaTime;
            float u = Mathf.Clamp01(mantleTime / MantleTime);
            var way = to - from;
            way.y = 0;
            her.Position = from + way * MantleOver(u) + Vector3.up * ((to.y - from.y) * MantleRise(u));
            her.Airborne = false;
            her.Up = Vector3.Slerp(her.Up ?? Vector3.up, Vector3.up, Mathf.Clamp01(f.DeltaTime * 6));
            if (way.sqrMagnitude > 1e-4f) FaceAlong(her, way, f.DeltaTime * 4);
            if (u >= 1)
            {
                mantling = false;
                her.Up = null;
                her.Facing = Level(her.Facing);
            }
        }

        /// <summary>
        /// Her body out of the rock: at her knees, hips, chest and head a ray from a metre and a half out comes back
        /// toward the rock; where the rock there is closer than <see cref="BodyDepth"/> in front of her (or she is
        /// in it), she comes out of it along the rock's facing (flat). The trail's own gap holds only where your
        /// hands were; a bulge between them swallowed her (2026-12-12). As a climber over a bulge: her FEET come
        /// out and she leans in, her hands kept where they hold (<paramref name="axis"/>: her body from her feet
        /// to them); only what that cannot clear moves all of her out. All of her out left her hands in the air
        /// over every bulge (2026-12-13). More at once; less, eased.
        /// </summary>
        Vector3 OffRock(FrameContext f, Vector3 feet, Vector3 normal, Vector3 up, out Vector3 axis)
        {
            axis = up;
            var n = new Vector3(normal.x, 0, normal.z);
            if (n.sqrMagnitude < 1e-3f)
            {
                pushed = lifted = 0;
                return feet;
            }
            n.Normalize();
            float reach = herHeight * handHeight.Value;
            float lift = 0, rest = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (float share in BodyHeights)
                {
                    var p = feet + up * (herHeight * share); // along her body, as it leans
                    // Only the rock she climbs: facing out, and no further out of her than she can be sunk in it (a
                    // boulder behind her back is not a reason to push her into it).
                    if (!f.Raycast(p + n * RockProbe, -n, RockProbe + BodyDepth, out var hit) || Vector3.Dot(hit.normal, n) <= 0.3f) continue;
                    float sunk = RockProbe - hit.distance;
                    if (sunk >= MaxSunk) continue;
                    float need = sunk + BodyDepth;
                    // Her feet out by x, her hands held: this height of her comes out by x × (1 − its share of her reach).
                    float k = Mathf.Max(0, 1 - herHeight * share / reach);
                    if (pass == 0) { if (k >= 0.3f) lift = Mathf.Max(lift, need / k); }
                    else rest = Mathf.Max(rest, need - lift * k);
                }
                if (pass == 0) lift = Mathf.Min(lift, MaxLift);
            }
            lifted = lift > lifted ? lift : Mathf.MoveTowards(lifted, lift, f.DeltaTime * 0.8f);
            pushed = rest > pushed ? rest : Mathf.MoveTowards(pushed, rest, f.DeltaTime * 0.8f);
            liftedMost = Mathf.Max(liftedMost, lifted);
            pushedMost = Mathf.Max(pushedMost, pushed);
            if (lifted > 1e-3f)
            {
                // Leaning in from her feet to where her hands were: never more than a slab's lean off upright.
                var lean = up * reach - n * lifted;
                if (lean.sqrMagnitude > 1e-4f) axis = Vector3.RotateTowards(Vector3.up, lean.normalized, MaxSlabLean * Mathf.Deg2Rad, 0);
            }
            return feet + n * (lifted + pushed);
        }

        static readonly float[] BodyHeights = { 0.25f, 0.5f, 0.8f, 0.95f }; // knees, hips, chest, head
        /// <summary>How far her body reaches toward the rock from her middle, metres; how far out the rays start.</summary>
        const float BodyDepth = 0.2f, RockProbe = 1.5f;
        /// <summary>The furthest her feet come off the rock while her hands hold on, metres.</summary>
        const float MaxLift = 1.2f;
        /// <summary>Rock further out of her middle than this is something else, not the face she is on, metres.</summary>
        const float MaxSunk = 0.8f;

        /// <summary>Off the rock: a leap to a spot beside you, or the follower.</summary>
        void Off(FrameContext f, PlayerInfo player)
        {
            on = null;
            pushed = lifted = 0;
            f.Her.Up = null;
            f.Her.Facing = Level(f.Her.Facing);
            if (player.Grounded && SpotNear(f, player.Feet, player.Forward, f.Follow.KeepDistance, out var spot) && LeapClear(f, spot)) return;
            f.Hold(player.Feet);
        }

        /// <summary>Her feet when her hands are <paramref name="along"/> metres up the trail: where your hands
        /// were her reach further down it — on the rock's own face, so a slope that leans back does not swallow
        /// her as a point straight below would — off the rock by the gap. Below the trail's first point, on down
        /// the face it starts on: straight down a slab is inside it, and she was pushed a metre out of it each
        /// time she took up a climb (2026-12-13).</summary>
        Vector3 Feet(ClimbTrail.Trail t, float along)
        {
            float back = along - herHeight * handHeight.Value;
            var foot = back >= 0 ? Hands(t, back) : Hands(t, 0) + BodyUp(Normal(t, 0), Vector3.up) * back;
            return foot + Normal(t, Mathf.Max(0, back)) * wallGap.Value;
        }

        /// <summary>How far off upright she leans back under a lip, or along a rope or a vine, degrees.</summary>
        const float MaxLean = 15f;
        /// <summary>How far off upright she leans in along a slab (rock leaning back), degrees; steeper than this the
        /// slope is nearly walked.</summary>
        const float MaxSlabLean = 60f;

        /// <summary>Her body's up on the rock: along its face (the world's up laid onto it), leaning in on a slab up to
        /// <see cref="MaxSlabLean"/>, back under a lip only up to <see cref="MaxLean"/>. On a rope or a vine (no face)
        /// along it, up to <see cref="MaxLean"/>.</summary>
        static Vector3 BodyUp(Vector3 normal, Vector3 along)
        {
            if (normal.sqrMagnitude < 1e-4f)
                return along.sqrMagnitude > 1e-4f ? Vector3.RotateTowards(Vector3.up, along.normalized, MaxLean * Mathf.Deg2Rad, 0) : Vector3.up;
            normal.Normalize();
            var face = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (face.sqrMagnitude < 1e-4f) return Vector3.up;
            return Vector3.RotateTowards(Vector3.up, face.normalized, (normal.y > 0 ? MaxSlabLean : MaxLean) * Mathf.Deg2Rad, 0);
        }

        /// <summary>Her body from her feet straight to where her hands hold (the trail's own points, off the rock by the
        /// gap), not along the face at her feet: over a rounded top the rock falls away from that line, and her hands,
        /// up her body, were in the air above it (2026-12-13). Only up and down the face: a trail that goes sideways
        /// does not tip her sideways. Leaning in up to <see cref="MaxSlabLean"/>, back up to <see cref="MaxLean"/>;
        /// where her middle then meets the rock, OffRock brings her feet out, her hands kept.</summary>
        static Vector3 ToHands(Vector3 faceUp, Vector3 feet, Vector3 hands, Vector3 normal)
        {
            var n = new Vector3(normal.x, 0, normal.z);
            if (n.sqrMagnitude < 1e-3f) return faceUp;
            n.Normalize();
            var chord = hands - feet;
            var across = Vector3.Cross(Vector3.up, n);
            chord -= across * Vector3.Dot(chord, across);
            if (chord.sqrMagnitude < 0.25f) return faceUp;
            bool leansIn = Vector3.Dot(new Vector3(chord.x, 0, chord.z), n) < 0;
            return Vector3.RotateTowards(Vector3.up, chord.normalized, (leansIn ? MaxSlabLean : MaxLean) * Mathf.Deg2Rad, 0);
        }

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
        bool WalkUp(FrameContext f, PlayerInfo player)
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
            // Her stop a little inside ArriveDistance: her gait halts there, so she does arrive.
            var step = WalkStep(f, player.Feet - dir * (ArriveDistance - StopInside));
            if (Walled(f, her, step, dir) || !f.GroundBelow(her.Position + step + Vector3.up, 2.5f, out var hit))
            {
                gait.Stop();
                return true;
            }
            her.Position = hit.point;
            her.Airborne = false;
            FaceWalk(her, dir, f.DeltaTime);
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
            var flatTarget = new Vector3(target.x, her.Position.y, target.z);
            var step = WalkStep(f, flatTarget - dir * (HerWork.PickDistance - StopInside));
            if (!Walled(f, her, step, dir) && Mathf.Abs(rise) <= LeapHeight && f.GroundBelow(her.Position + step + Vector3.up, 2.5f, out var hit))
            {
                her.Position = hit.point;
                her.Airborne = false;
                FaceWalk(her, dir, f.DeltaTime);
                return;
            }
            gait.Stop();
            // A rock, a bush, a drop or a step up in the way: a hop to beside the item, as she leaps after you.
            if (dist < LeapReach && SpotNear(f, target, -dir, HerWork.PickDistance * 0.7f, out var spot) && LeapClear(f, spot))
                return;
            work.Blocked = true;
            f.Hold(target);
        }

        /// <summary>How far inside the distance she walks up to (ArriveDistance, PickDistance) her gait stops her, metres:
        /// the gait halts a few centimetres on from its stop, and she counts as there only inside that distance.</summary>
        const float StopInside = 0.1f;

        /// <summary>Her step this frame toward <paramref name="aim"/> by her gait, slowing into a stop there (flat; she
        /// is not moved yet). A walk that takes over from something else that moved her goes on in her stride.</summary>
        Vector3 WalkStep(FrameContext f, Vector3 aim)
        {
            if (!walkedLast && !walkedNow) gait = Gait.Moving(f);
            walkedNow = true;
            return gait.Walk(f.Her.Position, aim, WalkSpeed, f.DeltaTime, stopThere: true);
        }

        /// <summary>Rock or a wall within her step (and a hand more) at her knees or her chest.</summary>
        static bool Walled(FrameContext f, Her her, Vector3 step, Vector3 toward)
        {
            float len = step.magnitude;
            var dir = len > 1e-5f ? step / len : toward;
            return f.Raycast(her.Position + Vector3.up * 0.5f, dir, len + 0.3f, out _) ||
                   f.Raycast(her.Position + Vector3.up * 1.2f, dir, len + 0.3f, out _);
        }

        /// <summary>Turns her the way her gait goes; toward <paramref name="toward"/> while it has her standing.</summary>
        void FaceWalk(Her her, Vector3 toward, float dt) => Face(her, gait.Speed > 0.05f ? gait.Direction : toward, dt);

        /// <summary>Turns her as <see cref="Face"/> does (its level part), then lays her facing onto her body's up. The
        /// engine takes her facing as her FULL forward once she has an up, and makes the up square to it: a level facing
        /// stood her upright on every slope whatever lean she was given, and her hands were in the air (2026-12-13).</summary>
        static void FaceAlong(Her her, Vector3 toward, float dt)
        {
            her.Facing = Level(her.Facing);
            Face(her, toward, dt);
            if (!her.Up.HasValue) return;
            var full = Vector3.ProjectOnPlane(her.Facing, her.Up.Value);
            if (full.sqrMagnitude > 1e-4f) her.Facing = full.normalized;
        }

        /// <summary>The level part of a facing, unit length (straight ahead when it has none).</summary>
        static Vector3 Level(Vector3 facing)
        {
            facing.y = 0;
            return facing.sqrMagnitude > 1e-6f ? facing.normalized : Vector3.forward;
        }

        static void Face(Her her, Vector3 toward, float dt)
        {
            toward.y = 0;
            if (toward.sqrMagnitude < 1e-4f) return;
            her.Facing = Vector3.RotateTowards(her.Facing, toward.normalized, 4.7f * dt, 0f);
        }
    }
}
