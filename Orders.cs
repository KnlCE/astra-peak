using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// What her AI asked her to do with her feet (<c>move</c>): follow you (what she does by default), wait
    /// where she stands, or walk up to you. <see cref="MountainBrain"/> carries it out. An order lapses
    /// <see cref="Grace"/> after her AI may no longer give it (Astra closed, the session ended, her tools
    /// switched off), and a new scout (a new run) starts afresh: a "stay" never keeps her waiting for good.
    /// The same rules as Astra for Valheim's <c>Orders</c>.
    /// </summary>
    sealed class Orders
    {
        public enum Mode { Follow, Stay, Come }

        /// <summary>How long she tries to walk up to you before she follows as usual again, seconds.</summary>
        public const float ComeFor = 10f;
        /// <summary>An order outlives a lost Link session this long, seconds: enough for a resume.</summary>
        public const float Grace = 10f;

        /// <summary>Whether her AI may still give orders (a live Link session with her tools granted).</summary>
        public System.Func<bool> Allowed;
        float disallowedSince = -1;
        object forScout;
        float comeUntil;

        public Mode Current { get; private set; } = Mode.Follow;

        /// <summary>Where she stood in the last frame she was drawn, and whether she was placed.</summary>
        public Vector3 HerPosition;
        public bool HerPlaced;

        public void Follow() => Current = Mode.Follow;

        public void Stay() => Current = Mode.Stay;

        public void Come()
        {
            Current = Mode.Come;
            comeUntil = Time.time + ComeFor;
        }

        /// <summary>She came up to you, or it took too long: she follows as usual again.</summary>
        public void Arrived()
        {
            if (Current == Mode.Come) Current = Mode.Follow;
        }

        public bool ComeExpired => Current == Mode.Come && Time.time > comeUntil;

        public void Reset()
        {
            Current = Mode.Follow;
            disallowedSince = -1;
        }

        /// <summary>Every frame she is placed: an order is for the scout it was given with, and lapses
        /// <see cref="Grace"/> after her AI may no longer give it.</summary>
        public void Check(object scout)
        {
            if (!ReferenceEquals(scout, forScout))
            {
                forScout = scout;
                Reset();
                return;
            }
            if (Current == Mode.Follow || (Allowed != null && Allowed()))
            {
                disallowedSince = -1;
                return;
            }
            if (disallowedSince < 0) disallowedSince = Time.unscaledTime;
            else if (Time.unscaledTime - disallowedSince > Grace) Reset();
        }
    }
}
