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
            // An item carries the points a scout's hands hold it by (Hand_R, Hand_L), each with a glove
            // on it that PEAK only shows while placing them: not hers to draw.
            HideUnder(look.transform, false);
            // Its particles (a puff of smoke where an item appears) would play on her: off too.
            foreach (var r in look.GetComponentsInChildren<ParticleSystemRenderer>(true)) r.enabled = false;
            bases[look] = look.transform.localScale;
            return look;
        }

        static readonly System.Collections.Generic.Dictionary<GameObject, Vector3> bases =
            new System.Collections.Generic.Dictionary<GameObject, Vector3>();

        /// <summary>A look let go of: its scale is forgotten.</summary>
        public static void Forget(GameObject look)
        {
            if (look != null) bases.Remove(look);
        }

        /// <summary>The look's own scale as copied (what HandScale/BackScale multiply).</summary>
        public static Vector3 BaseScale(GameObject look)
        {
            if (look != null && bases.TryGetValue(look, out var s)) return s;
            return look != null ? look.transform.localScale : Vector3.one;
        }

        /// <summary>The point a look is held by, in its root's frame WITH the root's scale (so a grip
        /// places it as <c>grip - turn * anchor</c>): the item's <c>Hand_R</c> (else <c>Hand_L</c>), or,
        /// with <paramref name="middle"/> or no hand point, the middle of what is drawn of it.</summary>
        public static Vector3 Anchor(GameObject look, bool middle)
        {
            var root = look.transform;
            Vector3 world;
            var hand = middle ? null : (Find(root, "Hand_R") ?? Find(root, "Hand_L"));
            if (hand != null) world = hand.position;
            else
            {
                bool any = false;
                var b = new Bounds();
                foreach (var r in look.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled) continue;
                    if (!any) { b = r.bounds; any = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (!any) return Vector3.zero;
                world = b.center;
            }
            return Vector3.Scale(root.InverseTransformPoint(world), root.localScale);
        }

        /// <summary>The look's longest side, as one of its root's axes (x, y or z): the box around what is
        /// drawn of it, in the root's own frame.</summary>
        public static Vector3 LongSide(GameObject look)
        {
            var root = look.transform;
            bool any = false;
            var box = new Bounds();
            foreach (var r in look.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled) continue;
                var local = r is SkinnedMeshRenderer s ? s.localBounds : r.GetComponent<MeshFilter>()?.sharedMesh?.bounds;
                if (local == null) continue;
                var b = local.Value;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = root.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; }
                    else box.Encapsulate(p);
                }
            }
            if (!any) return Vector3.up;
            var size = Vector3.Scale(box.size, root.localScale);
            return size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
        }

        /// <summary>How the point a scout's hand holds a look by (its <c>Hand_R</c>, else <c>Hand_L</c>) is
        /// turned in the look's root frame; identity without one. A scout's hand takes that point's turn, so
        /// turning the look by its inverse puts every item into her hand the same way.</summary>
        public static Quaternion HandTurn(GameObject look)
        {
            var root = look.transform;
            var hand = Find(root, "Hand_R") ?? Find(root, "Hand_L");
            return hand == null ? Quaternion.identity : Quaternion.Inverse(root.rotation) * hand.rotation;
        }

        /// <summary>What of a look is drawn, by path (for the log: which parts she shows).</summary>
        public static string Drawn(GameObject look)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var r in look.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(Path(r.transform, look.transform));
                if (sb.Length > 600) { sb.Append(" …"); break; }
            }
            return sb.Length == 0 ? "nothing" : sb.ToString();
        }

        static string Path(Transform t, Transform root)
        {
            var p = t.name;
            for (var x = t.parent; x != null && x != root; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var f = Find(root.GetChild(i), name);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Switches off every renderer under a hand point (Hand_R, Hand_L, Hand_…).</summary>
        static void HideUnder(Transform t, bool underHand)
        {
            underHand = underHand || t.name.StartsWith("Hand_");
            if (underHand)
                foreach (var r in t.GetComponents<Renderer>()) r.enabled = false;
            for (int i = 0; i < t.childCount; i++) HideUnder(t.GetChild(i), underHand);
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
