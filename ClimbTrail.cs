using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// Your climb, as she will climb it after you: while your scout holds on to a wall, a rope or a vine,
    /// the point your hands are at is written down every <see cref="Spacing"/> metres. A wall point is kept
    /// as it was (with the wall's normal: which way the rock faces); a rope or vine point keeps the rope and
    /// how far up it you were, so she climbs the rope where it hangs NOW, not where it swung then. Where you
    /// got off at the top (your feet, once you stand) ends the trail.
    /// <para>
    /// Every point is one your scout really held, so she never climbs where nobody can. A new climb (you
    /// grab rock again more than <see cref="NewClimbGap"/> from where the last one ended) starts a new trail;
    /// the last two are kept, so she can finish the one she is on while you start the next.
    /// </para>
    /// </summary>
    sealed class ClimbTrail
    {
        /// <summary>A point every this many metres of your climb.</summary>
        public const float Spacing = 0.3f;
        /// <summary>A grab this far from the last trail's end starts a new trail, metres.</summary>
        const float NewClimbGap = 3f;
        /// <summary>How long after you let go your first footing still ends the trail, seconds.</summary>
        const float ExitWithin = 2.5f;
        /// <summary>Standing no lower than this below where your hands last were is getting off at the
        /// top; lower is a fall (or a jump down), metres.</summary>
        public const float TopBelowHands = 1.2f;
        /// <summary>A trail longer than this keeps only its newest points.</summary>
        const int MaxPoints = 2000;

        public enum Kind { Wall, Rope, Vine }

        public struct Point
        {
            public Kind Kind;
            /// <summary>Where your hands were (a wall point), metres in the world.</summary>
            public Vector3 Hands;
            /// <summary>Which way the wall faced there (out of the rock), or zero on a rope or vine.</summary>
            public Vector3 Normal;
            /// <summary>The rope (PEAK's <c>Rope</c>) or vine (<c>JungleVine</c>) and how far up it.</summary>
            public Component Line;
            public float Percent;

            /// <summary>Where the hands are NOW: a rope or vine point where the line hangs this frame.</summary>
            public Vector3 Now()
            {
                if (Kind == Kind.Wall || Line == null) return Hands;
                var p = Kind == Kind.Rope ? RopePosition(Line, Percent) : VinePosition(Line, Percent);
                return p ?? Hands;
            }
        }

        public sealed class Trail
        {
            public readonly List<Point> Points = new List<Point>();
            /// <summary>Where you stood after the climb (null while you climb, or if you fell).</summary>
            public Vector3? Exit;
            public bool Open = true;
            /// <summary>The trail's length from its first point to each point, metres.</summary>
            public readonly List<float> Along = new List<float>();
            public float Length => Along.Count == 0 ? 0 : Along[Along.Count - 1];
        }

        readonly List<Trail> trails = new List<Trail>();
        float letGoAt = -100;

        /// <summary>The trail you climb now, or the last one you climbed (null: none yet this run).</summary>
        public Trail Latest => trails.Count == 0 ? null : trails[trails.Count - 1];

        /// <summary>Is <paramref name="t"/> still kept (a new climb drops the oldest)?</summary>
        public bool Holds(Trail t) => t != null && trails.Contains(t);

        public void Clear()
        {
            trails.Clear();
            letGoAt = -100;
        }

        /// <summary>Every frame: write down where you hold on, or where you got off.</summary>
        public void Frame()
        {
            if (!Hold(out var point))
            {
                var open = Latest;
                if (open != null && open.Open)
                {
                    open.Open = false;
                    letGoAt = Time.time;
                }
                if (open != null && open.Exit == null && Time.time - letGoAt < ExitWithin && PeakPlayer.Grounded)
                {
                    var feet = PeakPlayer.Locate()?.Feet;
                    // Off at the top (your feet above where your hands last were, near them), not a fall.
                    if (feet.HasValue && open.Points.Count > 0)
                    {
                        var last = open.Points[open.Points.Count - 1].Now();
                        if (feet.Value.y > last.y - TopBelowHands && Vector3.Distance(feet.Value, last) < 3f) open.Exit = feet.Value;
                    }
                    letGoAt = -100;
                }
                return;
            }
            var trail = Latest;
            var at = point.Now();
            // A grab after you got off at the top, or well below where the last climb ended (you dropped back and
            // climb it again), is a new climb: continuing the old trail made it up, down, up again, and she climbed
            // the wall over and over after you (2026-12-13, 59 points and 22.9 m on a 3 m wall).
            if (trail == null || (!trail.Open && (trail.Points.Count == 0 || trail.Exit != null
                || at.y < trail.Points[trail.Points.Count - 1].Now().y - TopBelowHands
                || Vector3.Distance(trail.Points[trail.Points.Count - 1].Now(), at) > NewClimbGap)))
            {
                trail = new Trail();
                trails.Add(trail);
                if (trails.Count > 2) trails.RemoveAt(0);
            }
            trail.Open = true;
            trail.Exit = null;
            if (trail.Points.Count > 0)
            {
                var last = trail.Points[trail.Points.Count - 1];
                float d = Vector3.Distance(last.Now(), at);
                if (d < Spacing && last.Kind == point.Kind) return;
                // Climbing back down the way you came takes those points off again: the trail stays the way UP,
                // not up and down the same holds.
                if (at.y < last.Now().y - Spacing * 0.5f && Retrace(trail, at)) return;
                trail.Along.Add(trail.Length + d);
            }
            else
            {
                trail.Along.Add(0);
            }
            trail.Points.Add(point);
            if (trail.Points.Count > MaxPoints)
            {
                float cut = trail.Along[1];
                trail.Points.RemoveAt(0);
                trail.Along.RemoveAt(0);
                for (int i = 0; i < trail.Along.Count; i++) trail.Along[i] -= cut;
            }
        }

        /// <summary>Back down over your own holds: cut the trail back to the newest earlier point near
        /// <paramref name="at"/> and say so; false when no earlier point is near (a new way down, kept).</summary>
        static bool Retrace(Trail trail, Vector3 at)
        {
            for (int j = trail.Points.Count - 2; j >= 0; j--)
            {
                if (Vector3.Distance(trail.Points[j].Now(), at) >= Spacing * 2) continue;
                int keep = j + 1;
                trail.Points.RemoveRange(keep, trail.Points.Count - keep);
                trail.Along.RemoveRange(keep, trail.Along.Count - keep);
                return true;
            }
            return false;
        }

        /// <summary>What your scout holds on to this frame, as a trail point.</summary>
        static bool Hold(out Point point)
        {
            point = default;
            var rope = PeakPlayer.OnRope(out float rp);
            if (rope != null)
            {
                point = new Point { Kind = Kind.Rope, Line = rope, Percent = rp };
                point.Hands = point.Now();
                return true;
            }
            var vine = PeakPlayer.OnVine(out float vp);
            if (vine != null)
            {
                point = new Point { Kind = Kind.Vine, Line = vine, Percent = vp };
                point.Hands = point.Now();
                return true;
            }
            if (PeakPlayer.OnWall(out var pos, out var normal) && pos != Vector3.zero)
            {
                point = new Point { Kind = Kind.Wall, Hands = pos, Normal = normal.normalized };
                return true;
            }
            return false;
        }

        // PEAK's own geometry of its lines: Rope.climbingAPI.GetPosition(percent), JungleVine.GetPosition(percent, 0, 0).
        static readonly GameType RopeType = GameType.Find("Rope");
        static readonly GameType RopeApiType = GameType.Find("RopeClimbingAPI");
        static readonly GameType VineType = GameType.Find("JungleVine");
        static readonly Member<Component> RopeApi = RopeType.Member<Component>("climbingAPI");
        static readonly MethodInfo RopeGetPosition = Peak.Method(RopeApiType, "GetPosition", false, typeof(float));
        static readonly MethodInfo VineGetPosition = Peak.Method(VineType, "GetPosition", false, typeof(float), typeof(int), typeof(int));

        static Vector3? RopePosition(Component rope, float percent)
        {
            var api = RopeApi.Get(rope);
            if (api == null || RopeGetPosition == null) return null;
            return Peak.Call<Vector3?>(RopeGetPosition, api, null, percent);
        }

        static Vector3? VinePosition(Component vine, float percent)
        {
            if (VineGetPosition == null) return null;
            return Peak.Call<Vector3?>(VineGetPosition, vine, null, percent, 0, 0);
        }
    }
}
