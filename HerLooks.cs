using Astra.Sdk;
using BepInEx.Configuration;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// What she visibly carries: an item in her right hand (the moment she hands you one, or picks one up)
    /// and a backpack on her back (while her bag holds anything; yours, if she carries yours). Each is a
    /// <see cref="Looks"/> copy of PEAK's own model, placed at her bone in every picture of her by the
    /// foundation (<c>HoldItem</c>), so it moves with her. Nobody else sees them.
    /// <para>
    /// Her bones are hers, not a scout's: where an item sits on a bone, and how it is turned, is in this
    /// plugin's config (<c>[Looks]</c>), in the bone's frame (at rest +X her left, +Y up, +Z behind her),
    /// and is read again every frame, so it can be tuned while she stands there. The grip is where the
    /// item's own ANCHOR goes: the middle of what is drawn of it (an item's <c>Hand_R</c> is a scout's
    /// wrist, a hand's length off the item), with its longest side along her thumb (<c>HandAlong</c>).
    /// </para>
    /// </summary>
    sealed class HerLooks
    {
        public const string HandBone = "rightHand";
        public const string BackBone = "chest";

        readonly GameIntegration astra;
        readonly ConfigEntry<string> handGrip, handTurn, handAlong, backGrip, backTurn;
        readonly ConfigEntry<float> handScale, backScale;
        readonly BepInEx.Logging.ManualLogSource log;
        HeldItem hand, back;
        Component handOf, backOf;
        // Each look's anchor, in its root's frame with the root's scale (see Looks.Anchor), and the turn that
        // lines its hand point up with her bone (Looks.HandTurn; a backpack: none).
        Vector3 handAnchor, backAnchor;
        Quaternion handBase = Quaternion.identity, backBase = Quaternion.identity;
        Vector3 handLong = Vector3.up;

        public HerLooks(GameIntegration astra, ConfigFile config, BepInEx.Logging.ManualLogSource log)
        {
            this.astra = astra;
            this.log = log;
            // Her bones' frames, as found in the game (2026-12-11: a backpack at -Z sat on her FRONT, an item at
            // +X at her wrist): at rest +Y up, -Z in front of her, +X her left; her right hand's thumb, hanging at
            // her side, points -Z, its fingers -X.
            handGrip = config.Bind("Looks", "HandGrip", "-0.07,-0.03,0", "Where the middle of an item sits in her right hand, metres in its bone's frame (x,y,z): in her palm.");
            handAlong = config.Bind("Looks", "HandAlong", "0,0,-1", "The way an item's longest side lies in her right hand, in its bone's frame: along her thumb, as a fist holds a bottle.");
            handTurn = config.Bind("Looks", "HandTurn", "0,0,0", "Then how an item in her right hand is turned more, degrees (x,y,z).");
            handScale = config.Bind("Looks", "HandScale", 0.6f, "An item in her hand, at this size of a scout's (her hands are far smaller).");
            backGrip = config.Bind("Looks", "BackGrip", "0,0,0.25", "Where the middle of her backpack sits, metres in her chest bone's frame (+Z is behind her).");
            backTurn = config.Bind("Looks", "BackTurn", "0,180,0", "How her backpack is turned, degrees (x,y,z): its straps toward her.");
            backScale = config.Bind("Looks", "BackScale", 0.75f, "Her backpack, at this size of a scout's.");
            astra.UseBones(HandBone, BackBone);
        }

        /// <summary>The item in her right hand (a prefab), or null for an empty hand.</summary>
        public Component InHand => handOf;

        /// <summary>The backpack on her back (a prefab), or null.</summary>
        public Component OnBack => backOf;

        public void Hand(Component prefab) => Show(ref hand, ref handOf, ref handAnchor, ref handBase, prefab, HandBone, handGrip, handTurn, handScale, false, "Astra's hand: ");

        public void Back(Component prefab) => Show(ref back, ref backOf, ref backAnchor, ref backBase, prefab, BackBone, backGrip, backTurn, backScale, true, "Astra's back: ");

        /// <summary>Every frame: the grips as the config says now.</summary>
        public void Frame()
        {
            if (hand != null && hand.Item != null) handBase = Along(handLong);
            Grip(hand, handAnchor, handBase, handGrip, handTurn, handScale);
            Grip(back, backAnchor, backBase, backGrip, backTurn, backScale);
        }

        /// <summary>Nothing in her hand or on her back (a new run, the game closing).</summary>
        public void Clear()
        {
            Hand(null);
            Back(null);
        }

        void Show(ref HeldItem held, ref Component of, ref Vector3 anchor, ref Quaternion turnBase, Component prefab, string bone,
            ConfigEntry<string> grip, ConfigEntry<string> turn, ConfigEntry<float> scale, bool middle, string name)
        {
            if (prefab == of && (prefab == null || held != null)) return;
            if (held != null)
            {
                var old = held.Item;
                held.Release();
                held = null;
                if (old != null)
                {
                    Looks.Forget(old);
                    Object.Destroy(old);
                }
            }
            of = prefab;
            if (prefab == null) return;
            var look = Looks.OfItem(prefab, name + prefab.gameObject.name);
            if (look == null) return;
            // Held by the middle of what is drawn of it: an item's Hand_R is a SCOUT's wrist, a hand's
            // length off the item for those big hands, so in hers it would float beside her.
            anchor = Looks.Anchor(look, true);
            if (!middle) handLong = Looks.LongSide(look);
            turnBase = middle ? Quaternion.identity : Along(handLong);
            log?.LogInfo($"[looks] {look.name}: middle {anchor.ToString("F3")}, longest side {Looks.LongSide(look)}; drawn: {Looks.Drawn(look)}");
            held = astra.HoldItem(look, bone, Vector3.zero, Quaternion.identity);
            Grip(held, anchor, turnBase, grip, turn, scale);
        }

        /// <summary>The turn that lays a hand item's longest side the way <c>HandAlong</c> says.</summary>
        Quaternion Along(Vector3 longSide)
        {
            var along = Probe.Vector(handAlong.Value, new Vector3(0, 0, -1));
            if (along.sqrMagnitude < 1e-6f) along = new Vector3(0, 0, -1);
            return Quaternion.FromToRotation(longSide, along.normalized);
        }

        /// <summary>The look at its size, turned as the config says (after <paramref name="turnBase"/>), with its
        /// anchor at the grip point.</summary>
        static void Grip(HeldItem held, Vector3 anchor, Quaternion turnBase, ConfigEntry<string> grip, ConfigEntry<string> turn, ConfigEntry<float> scale)
        {
            if (held == null || held.Item == null) return;
            float k = Mathf.Clamp(scale.Value, 0.05f, 5f);
            var root = held.Item.transform;
            if (root.localScale != Looks.BaseScale(held.Item) * k) root.localScale = Looks.BaseScale(held.Item) * k;
            var rotation = Quaternion.Euler(Probe.Vector(turn.Value, Vector3.zero)) * turnBase;
            held.GripRotation = rotation;
            held.GripPosition = Probe.Vector(grip.Value, Vector3.zero) - rotation * (anchor * k);
        }
    }
}
