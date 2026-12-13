using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// Her one piece of work that outlasts a call: going to an item on the ground to pick it up for you
    /// (<c>pick_up</c>). <see cref="MountainBrain"/> walks her there and says when she is <see cref="Arrived"/>;
    /// <see cref="PeakLink"/> then picks it up through the game, or ends the work, and tells Astra how it
    /// ended (<c>work_ended</c>). The same split as Astra for Valheim's <c>Work</c>.
    /// </summary>
    sealed class HerWork
    {
        /// <summary>How long she may take to get to the item, seconds; past it the work ends as too far.</summary>
        public const float FetchFor = 15f;
        /// <summary>She picks the item up from this close, flat metres.</summary>
        public const float PickDistance = 1.1f;

        float until;

        /// <summary>The item she goes for (a live one on the ground), or null.</summary>
        public Component Target { get; private set; }

        public bool Active => Target != null;

        /// <summary>An errand was under way and its item is gone from the run (destroyed: Unity's null), with
        /// nobody told yet.</summary>
        public bool Lost => fetching && Target == null;
        bool fetching;

        /// <summary>The brain brought her within reach of it.</summary>
        public bool Arrived;

        /// <summary>The brain found no way to it (a wall, a drop, no ground beside it).</summary>
        public bool Blocked;

        /// <summary>Where the item lies now (it may roll), or her own feet if it is gone.</summary>
        public Vector3 TargetAt => Target != null ? Target.transform.position : Vector3.zero;

        /// <summary>The time she had is over.</summary>
        public bool Expired => Active && Time.time > until;

        public void Fetch(Component item)
        {
            Target = item;
            fetching = true;
            Arrived = false;
            Blocked = false;
            until = Time.time + FetchFor;
        }

        public void Clear()
        {
            Target = null;
            fetching = false;
            Arrived = false;
            Blocked = false;
        }
    }
}
