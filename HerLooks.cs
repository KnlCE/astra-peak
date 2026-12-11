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
    /// plugin's config (<c>[Looks]</c>), in the bone's frame (at rest +X her left, +Y up, +Z her facing),
    /// and is read again every frame, so it can be tuned while she stands there. The grip is where the
    /// item's own ANCHOR goes: an item's <c>Hand_R</c> (the point a scout's right hand holds it by), a
    /// backpack's middle — so the numbers mean the same for every item.
    /// </para>
    /// </summary>
    sealed class HerLooks
    {
        public const string HandBone = "rightHand";
        public const string BackBone = "chest";

        readonly GameIntegration astra;
        readonly ConfigEntry<string> handGrip, handTurn, backGrip, backTurn;
        readonly ConfigEntry<float> handScale, backScale;
        readonly BepInEx.Logging.ManualLogSource log;
        HeldItem hand, back;
        Component handOf, backOf;
        // Each look's anchor, in its root's frame with the root's scale (see Looks.Anchor).
        Vector3 handAnchor, backAnchor;

        public HerLooks(GameIntegration astra, ConfigFile config, BepInEx.Logging.ManualLogSource log)
        {
            this.astra = astra;
            this.log = log;
            handGrip = config.Bind("Looks", "HandGrip", "0,-0.02,0.04", "Where the point a scout holds an item by (its Hand_R) sits in her right hand, metres in its bone's frame (x,y,z; +X her left, +Y up, +Z her facing).");
            handTurn = config.Bind("Looks", "HandTurn", "0,0,0", "How an item in her right hand is turned, degrees (x,y,z).");
            handScale = config.Bind("Looks", "HandScale", 1f, "An item in her hand, at this size of a scout's.");
            backGrip = config.Bind("Looks", "BackGrip", "0,0,-0.25", "Where the middle of her backpack sits, metres in her chest bone's frame (-Z is behind her).");
            backTurn = config.Bind("Looks", "BackTurn", "0,0,0", "How her backpack is turned, degrees (x,y,z).");
            backScale = config.Bind("Looks", "BackScale", 1f, "Her backpack, at this size of a scout's.");
            astra.UseBones(HandBone, BackBone);
        }

        /// <summary>The item in her right hand (a prefab), or null for an empty hand.</summary>
        public Component InHand => handOf;

        /// <summary>The backpack on her back (a prefab), or null.</summary>
        public Component OnBack => backOf;

        public void Hand(Component prefab) => Show(ref hand, ref handOf, ref handAnchor, prefab, HandBone, handGrip, handTurn, handScale, false, "Astra's hand: ");

        public void Back(Component prefab) => Show(ref back, ref backOf, ref backAnchor, prefab, BackBone, backGrip, backTurn, backScale, true, "Astra's back: ");

        /// <summary>Every frame: the grips as the config says now.</summary>
        public void Frame()
        {
            Grip(hand, handAnchor, handGrip, handTurn, handScale);
            Grip(back, backAnchor, backGrip, backTurn, backScale);
        }

        /// <summary>Nothing in her hand or on her back (a new run, the game closing).</summary>
        public void Clear()
        {
            Hand(null);
            Back(null);
        }

        void Show(ref HeldItem held, ref Component of, ref Vector3 anchor, Component prefab, string bone,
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
            anchor = Looks.Anchor(look, middle);
            log?.LogInfo($"[looks] {look.name}: anchor {anchor.ToString("F3")}; drawn: {Looks.Drawn(look)}");
            held = astra.HoldItem(look, bone, Vector3.zero, Quaternion.identity);
            Grip(held, anchor, grip, turn, scale);
        }

        /// <summary>The look at its size, turned as the config says, with its anchor at the grip point.</summary>
        static void Grip(HeldItem held, Vector3 anchor, ConfigEntry<string> grip, ConfigEntry<string> turn, ConfigEntry<float> scale)
        {
            if (held == null || held.Item == null) return;
            float k = Mathf.Clamp(scale.Value, 0.05f, 5f);
            var root = held.Item.transform;
            if (root.localScale != Looks.BaseScale(held.Item) * k) root.localScale = Looks.BaseScale(held.Item) * k;
            var rotation = Quaternion.Euler(Probe.Vector(turn.Value, held.GripRotation.eulerAngles));
            held.GripRotation = rotation;
            held.GripPosition = Probe.Vector(grip.Value, Vector3.zero) - rotation * (anchor * k);
        }
    }
}
