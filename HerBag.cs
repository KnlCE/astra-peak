using System.Collections.Generic;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// Her own bag: four places, like a backpack's, for what you gave her or she picked up. Each place keeps
    /// an item the way PEAK keeps one in a pocket — its number and its data (<c>ItemInstanceData</c>: bites
    /// left, a rope's length, a backpack's contents) — so what she hands back is exactly what she took.
    /// What she carries weighs nothing on you: that is the point of a companion with a bag.
    /// <para>
    /// It lasts a run, like your own pockets: a new scout (a new run, or the game started again) finds it
    /// empty. It is in this plugin's memory only, never in the run's network state: other players' games
    /// never hear of it.
    /// </para>
    /// </summary>
    sealed class HerBag
    {
        public const int Places = 4;

        public struct Thing
        {
            public ushort Number;
            public object Data;
            public string Id => Items.IdOf(Number);
            public Component Prefab => PeakWorld.Prefab(Number);
        }

        readonly List<Thing> things = new List<Thing>();
        object forScout;

        public int Count => things.Count;
        public int Free => Places - things.Count;
        public IReadOnlyList<Thing> All => things;

        /// <summary>A new scout: the bag is a new run's, empty. True when it was emptied now.</summary>
        public bool Check(object scout)
        {
            if (ReferenceEquals(scout, forScout)) return false;
            forScout = scout;
            bool had = things.Count > 0;
            things.Clear();
            return had;
        }

        public bool Add(ushort number, object data)
        {
            if (things.Count >= Places) return false;
            things.Add(new Thing { Number = number, Data = data });
            return true;
        }

        /// <summary>The first thing of this number in her bag, or -1.</summary>
        public int IndexOf(ushort number)
        {
            for (int i = 0; i < things.Count; i++)
                if (things[i].Number == number) return i;
            return -1;
        }

        public Thing At(int index) => things[index];

        public void RemoveAt(int index) => things.RemoveAt(index);

        /// <summary>The backpack she wears: yours, if she carries yours, else none (her own plain one
        /// is <see cref="HerLooks"/>' business).</summary>
        public Component CarriedBackpack()
        {
            foreach (var t in things)
            {
                var p = t.Prefab;
                if (PeakWorld.IsBackpack(p)) return p;
            }
            return null;
        }
    }
}
