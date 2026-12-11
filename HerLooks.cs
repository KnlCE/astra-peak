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
    /// and is read again every frame, so it can be tuned while she stands there.
    /// </para>
    /// </summary>
    sealed class HerLooks
    {
        public const string HandBone = "rightHand";
        public const string BackBone = "chest";

        readonly GameIntegration astra;
        readonly ConfigEntry<string> handGrip, handTurn, backGrip, backTurn;
        HeldItem hand, back;
        Component handOf, backOf;

        public HerLooks(GameIntegration astra, ConfigFile config)
        {
            this.astra = astra;
            handGrip = config.Bind("Looks", "HandGrip", "0,-0.02,0.06", "Where an item sits in her right hand, metres in its bone's frame (x,y,z; +X her left, +Y up, +Z her facing).");
            handTurn = config.Bind("Looks", "HandTurn", "0,0,0", "How an item in her right hand is turned, degrees (x,y,z).");
            backGrip = config.Bind("Looks", "BackGrip", "0,0,-0.18", "Where her backpack sits, metres in her chest bone's frame (-Z is behind her).");
            backTurn = config.Bind("Looks", "BackTurn", "0,0,0", "How her backpack is turned, degrees (x,y,z).");
            astra.UseBones(HandBone, BackBone);
        }

        /// <summary>The item in her right hand (a prefab), or null for an empty hand.</summary>
        public Component InHand => handOf;

        /// <summary>The backpack on her back (a prefab), or null.</summary>
        public Component OnBack => backOf;

        public void Hand(Component prefab) => Show(ref hand, ref handOf, prefab, HandBone, handGrip, handTurn, "Astra's hand: ");

        public void Back(Component prefab) => Show(ref back, ref backOf, prefab, BackBone, backGrip, backTurn, "Astra's back: ");

        /// <summary>Every frame: the grips as the config says now.</summary>
        public void Frame()
        {
            Grip(hand, handGrip, handTurn);
            Grip(back, backGrip, backTurn);
        }

        /// <summary>Nothing in her hand or on her back (a new run, the game closing).</summary>
        public void Clear()
        {
            Hand(null);
            Back(null);
        }

        void Show(ref HeldItem held, ref Component of, Component prefab, string bone,
            ConfigEntry<string> grip, ConfigEntry<string> turn, string name)
        {
            if (prefab == of && (prefab == null || held != null)) return;
            if (held != null)
            {
                var old = held.Item;
                held.Release();
                held = null;
                if (old != null) Object.Destroy(old);
            }
            of = prefab;
            if (prefab == null) return;
            var look = Looks.OfItem(prefab, name + prefab.gameObject.name);
            if (look == null) return;
            held = astra.HoldItem(look, bone, Probe.Vector(grip.Value, Vector3.zero), Quaternion.Euler(Probe.Vector(turn.Value, Vector3.zero)));
        }

        static void Grip(HeldItem held, ConfigEntry<string> grip, ConfigEntry<string> turn)
        {
            if (held == null) return;
            held.GripPosition = Probe.Vector(grip.Value, held.GripPosition);
            held.GripRotation = Quaternion.Euler(Probe.Vector(turn.Value, held.GripRotation.eulerAngles));
        }
    }
}
