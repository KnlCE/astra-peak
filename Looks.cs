using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// The LOOK of a PEAK item, for her: a copy of the item's model from your own game, with every game
    /// script, collider, rigidbody and network object taken off before it ever wakes. It is a picture:
    /// nothing in the run touches it, PEAK never counts it as an item, and nobody else sees it.
    /// <para>
    /// The copy is made under a parent that is switched off, so none of PEAK's scripts on it runs
    /// (<c>Item.Awake</c> would put it in <c>Item.ALL_ITEMS</c>, and its <c>PhotonView</c> would ask the
    /// network for an id); only once it is stripped is it taken out into the scene.
    /// </para>
    /// </summary>
    static class Looks
    {
        static GameObject asleep;

        /// <summary>A stripped copy of <paramref name="source"/> (a prefab or a part of one), active, at the
        /// scene root, or null.</summary>
        public static GameObject Copy(GameObject source, string name)
        {
            if (source == null) return null;
            if (asleep == null)
            {
                asleep = new GameObject("Astra looks (asleep)");
                asleep.SetActive(false);
                Object.DontDestroyOnLoad(asleep);
            }
            var look = Object.Instantiate(source, asleep.transform, false);
            look.name = name;
            Strip(look);
            look.transform.SetParent(null, false);
            look.SetActive(true);
            return look;
        }

        /// <summary>A copy of an item as it looks carried: a backpack's carried mesh (not the one it has on
        /// the ground), any other item whole.</summary>
        public static GameObject OfItem(Component prefab, string name)
        {
            if (prefab == null) return null;
            var look = Copy(prefab.gameObject, name);
            if (look == null) return null;
            if (PeakWorld.IsBackpack(prefab) && PeakWorld.BackpackMeshes(prefab, out var ground, out var carried))
            {
                // The same two meshes, in the copy: found by name under it (the prefab's own objects are
                // not the copy's).
                if (ground != null) SetActive(look.transform, ground.name, false);
                if (carried != null) SetActive(look.transform, carried.name, true);
            }
            return look;
        }

        /// <summary>Only the look: no script of the game (its network object among them), no joint, no
        /// collider (nothing may bump into it), no rigidbody, no sound.</summary>
        static void Strip(GameObject look)
        {
            foreach (var j in look.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
            // A script another one requires ([RequireComponent]) goes only after it: a few passes.
            for (int pass = 0; pass < 4; pass++)
            {
                var scripts = look.GetComponentsInChildren<MonoBehaviour>(true);
                if (scripts.Length == 0) break;
                foreach (var b in scripts)
                {
                    try { Object.DestroyImmediate(b); }
                    catch { /* required by one still there: the next pass */ }
                }
            }
            foreach (var c in look.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var r in look.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(r);
            foreach (var a in look.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(a);
        }

        static void SetActive(Transform root, string name, bool on)
        {
            if (root.name == name)
            {
                root.gameObject.SetActive(on);
                return;
            }
            for (int i = 0; i < root.childCount; i++) SetActive(root.GetChild(i), name, on);
        }
    }
}
