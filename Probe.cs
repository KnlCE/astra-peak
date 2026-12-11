using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Astra.Sdk;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// The measurement before her items and her climbing are built (docs/PROBE.md): OFF unless
    /// <c>[Probe] Enabled</c> is set in this plugin's config, and never in a release's default. While on, it
    /// writes what PEAK says about the run every two seconds (alone or not, your pockets, your climb), and
    /// its keys try the pieces her items are made of:
    /// <list type="bullet">
    /// <item>F6 — the look of the item in your hands (else your first pocket's) in her right hand;</item>
    /// <item>F7 — the look of your backpack (else PEAK's plain one) on her back;</item>
    /// <item>F8 — (alone only) the item in your hands (with empty hands, your backpack) goes into the probe's
    /// bag, as PEAK takes eaten food;</item>
    /// <item>F9 — (alone only) the last item of the probe's bag back to you (into your hands, a backpack onto
    /// your back), with its data;</item>
    /// <item>F10 — PEAK's item list into <c>BepInEx/config/astra.peak.items.tsv</c>;</item>
    /// <item>F11, held while you climb — (alone only) PEAK's helping hand pulls you to her right hand.</item>
    /// </list>
    /// An edit of the config file is read again within two seconds (a grip tuned while she stands there).
    /// </summary>
    sealed class Probe
    {
        static readonly GameType CharacterType = GameType.Find("Character");
        static readonly GameType CharacterDataType = GameType.Find("CharacterData");
        static readonly GameType CharacterRefsType = GameType.Find("CharacterRefs");
        static readonly GameType AfflictionsType = GameType.Find("CharacterAfflictions");
        static readonly Member<object> Data = CharacterType.Member<object>("data");
        static readonly Member<object> Refs = CharacterType.Member<object>("refs");
        static readonly Member<object> Afflictions = CharacterRefsType.Member<object>("afflictions");
        static readonly Member<float[]> Statuses = AfflictionsType.Member<float[]>("currentStatuses");
        static readonly Member<bool> IsClimbing = CharacterDataType.Member<bool>("isClimbing");
        static readonly Member<bool> IsRopeClimbing = CharacterDataType.Member<bool>("isRopeClimbing");
        static readonly Member<bool> IsVineClimbing = CharacterDataType.Member<bool>("isVineClimbing");
        static readonly Member<Vector3> ClimbPos = CharacterDataType.Member<Vector3>("climbPos");
        static readonly Member<Vector3> ClimbNormal = CharacterDataType.Member<Vector3>("climbNormal");
        static readonly Member<float> RopePercent = CharacterDataType.Member<float>("ropePercent");
        static readonly Member<float> VinePercent = CharacterDataType.Member<float>("vinePercent");
        static readonly Member<float> Stamina = CharacterDataType.Member<float>("currentStamina");
        static readonly Member<Component> HeldRope = CharacterDataType.Member<Component>("heldRope");
        static readonly Member<Component> HeldVine = CharacterDataType.Member<Component>("heldVine");
        static readonly GameType CharacterGrabbingType = GameType.Find("CharacterGrabbing");
        static readonly Member<Vector3> Center = CharacterType.Member<Vector3>("Center");
        static readonly Member<object> Grabbing = CharacterRefsType.Member<object>("grabbing");
        static readonly System.Reflection.MethodInfo EnviroGrabM =
            Peak.Method(CharacterGrabbingType, "EnviroGrab", false, typeof(GameObject), typeof(float));

        static readonly string[] StatusNames =
            { "injury", "hunger", "cold", "poison", "crab", "curse", "drowsy", "weight", "hot", "thorns", "spores", "web", "arrow", "petrify", "flytrap" };

        readonly GameIntegration astra;
        readonly ManualLogSource log;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigFile config;
        readonly ConfigEntry<KeyboardShortcut> handKey, backKey, takeKey, giveKey, dumpKey, helpKey;
        readonly ConfigEntry<string> handGrip, handTurn, backGrip, backTurn;
        readonly List<KeyValuePair<ushort, object>> bag = new List<KeyValuePair<ushort, object>>();
        HeldItem hand, back;
        float nextLine, nextReload;
        DateTime configWritten;
        Vector3 lastClimb;
        GameObject grabPoint;
        bool helping;

        public Probe(GameIntegration astra, ConfigFile config, ManualLogSource log)
        {
            this.astra = astra;
            this.log = log;
            this.config = config;
            enabled = config.Bind("Probe", "Enabled", false, "The measurement (docs/PROBE.md): logs the run and enables the probe's keys. Off for play.");
            handKey = config.Bind("Probe", "HandKey", new KeyboardShortcut(KeyCode.F6), "Her right hand: the look of the item in yours.");
            backKey = config.Bind("Probe", "BackKey", new KeyboardShortcut(KeyCode.F7), "Her back: the look of your backpack.");
            takeKey = config.Bind("Probe", "TakeKey", new KeyboardShortcut(KeyCode.F8), "Alone only: the item in your hands into the probe's bag.");
            giveKey = config.Bind("Probe", "GiveKey", new KeyboardShortcut(KeyCode.F9), "Alone only: the probe bag's last item back into your hands.");
            dumpKey = config.Bind("Probe", "DumpKey", new KeyboardShortcut(KeyCode.F10), "PEAK's item list into BepInEx/config/astra.peak.items.tsv.");
            helpKey = config.Bind("Probe", "HelpKey", new KeyboardShortcut(KeyCode.F11), "Alone only, held while you climb: PEAK's helping hand (EnviroGrab) pulls you to her right hand.");
            handGrip = config.Bind("Probe", "HandGrip", "0,0,0", "The hand look's place in her right hand bone's frame (metres x,y,z; +X her left, +Y up, +Z her facing).");
            handTurn = config.Bind("Probe", "HandTurn", "0,0,0", "The hand look's turn in that frame (degrees x,y,z).");
            backGrip = config.Bind("Probe", "BackGrip", "0,0,-0.18", "The backpack look's place in her chest bone's frame (metres x,y,z; -Z is behind her).");
            backTurn = config.Bind("Probe", "BackTurn", "0,0,0", "The backpack look's turn in that frame (degrees x,y,z).");
        }

        public void Frame()
        {
            ReloadWhenEdited();
            if (!enabled.Value) return;
            helping = helpKey.Value.IsPressed();
            if (hand != null)
            {
                hand.GripPosition = Vector(handGrip.Value, hand.GripPosition);
                hand.GripRotation = Quaternion.Euler(Vector(handTurn.Value, hand.GripRotation.eulerAngles));
            }
            if (back != null)
            {
                back.GripPosition = Vector(backGrip.Value, back.GripPosition);
                back.GripRotation = Quaternion.Euler(Vector(backTurn.Value, back.GripRotation.eulerAngles));
            }
            if (handKey.Value.IsDown()) ToggleHand();
            if (backKey.Value.IsDown()) ToggleBack();
            if (takeKey.Value.IsDown()) Take();
            if (giveKey.Value.IsDown()) Give();
            if (dumpKey.Value.IsDown()) Dump();
            LogClimb();
            if (Time.unscaledTime >= nextLine)
            {
                nextLine = Time.unscaledTime + 2f;
                log.LogInfo("[probe] " + Line());
            }
        }

        /// <summary>
        /// While the help key is held, you climb and you are alone: PEAK's own helping hand — what its
        /// <c>EnviroHelpingHand</c> does to a scout below a grab point — with her right hand as the point (or,
        /// without a picture of her, 1.5 m above you): <c>CharacterGrabbing.EnviroGrab(point, 70)</c> each
        /// physics step, which drags your scout toward it and stops your fall, as a friend's hand does.
        /// </summary>
        public void FixedFrame()
        {
            if (!enabled.Value || !helping || !PeakWorld.Alone) return;
            var c = CharacterType.Static<object>("localCharacter");
            var d = Data.Get(c);
            if (d == null || !IsClimbing.Get(d)) return;
            var you = Center.Get(c);
            var point = astra.TryBone("rightHand", out var at, out _) ? at : you + Vector3.up * 1.5f;
            if (point.y < you.y + 0.1f) return; // a hand helps you UP, never down
            if (grabPoint == null) grabPoint = new GameObject("Astra's helping hand (probe)");
            grabPoint.transform.position = point;
            Peak.Run(EnviroGrabM, Grabbing.Get(Refs.Get(c)), grabPoint, 70f);
        }

        // The config file edited (a grip tuned while she stands there): read again, at most every 2 s.
        void ReloadWhenEdited()
        {
            if (Time.unscaledTime < nextReload) return;
            nextReload = Time.unscaledTime + 2f;
            try
            {
                var written = File.GetLastWriteTimeUtc(config.ConfigFilePath);
                if (configWritten != default && written != configWritten) config.Reload();
                configWritten = written;
            }
            catch
            {
                // no file yet
            }
        }

        string Line()
        {
            var sb = new StringBuilder();
            sb.Append("alone=").Append(PeakWorld.Alone).Append(" (").Append(PeakWorld.AloneFacts).Append(") airport=").Append(PeakWorld.InAirport);
            sb.Append(" hands=").Append(Inventory.Selected);
            for (byte s = 0; s <= Inventory.BackSlot; s++)
            {
                sb.Append(s == Inventory.BackSlot ? " back=" : $" slot{s}=");
                sb.Append(Inventory.Peek(s, out var prefab, out var data) ? $"{PeakWorld.IdOf(prefab)}:{prefab.gameObject.name}{(data == null ? "" : "+data")}" : "-");
            }
            var c = CharacterType.Static<object>("localCharacter");
            var d = Data.Get(c);
            sb.Append(" stamina=").Append(Stamina.Get(d).ToString("0.00", CultureInfo.InvariantCulture));
            var statuses = Statuses.Get(Afflictions.Get(Refs.Get(c)));
            if (statuses != null)
                for (int i = 0; i < statuses.Length && i < StatusNames.Length; i++)
                    if (statuses[i] > 0.001f) sb.Append(' ').Append(StatusNames[i]).Append('=').Append(statuses[i].ToString("0.00", CultureInfo.InvariantCulture));
            sb.Append(" bag=").Append(bag.Count);
            return sb.ToString();
        }

        // While you climb: a line for every 0.3 m of your hands' path on a wall, and where you are on a rope
        // or a vine — the trail her climbing would follow.
        void LogClimb()
        {
            var d = Data.Get(CharacterType.Static<object>("localCharacter"));
            if (d == null) return;
            if (IsClimbing.Get(d))
            {
                var p = ClimbPos.Get(d);
                if ((p - lastClimb).sqrMagnitude < 0.09f) return;
                lastClimb = p;
                log.LogInfo($"[probe] wall pos={F(p)} normal={F(ClimbNormal.Get(d))}");
            }
            else if (IsRopeClimbing.Get(d))
            {
                log.LogInfo($"[probe] rope {HeldRope.Get(d)?.name} at {RopePercent.Get(d):0.00}");
            }
            else if (IsVineClimbing.Get(d))
            {
                log.LogInfo($"[probe] vine {HeldVine.Get(d)?.name} at {VinePercent.Get(d):0.00}");
            }
        }

        void ToggleHand()
        {
            if (hand != null)
            {
                Drop(ref hand);
                return;
            }
            int slot = Inventory.Selected >= 0 ? Inventory.Selected : 0;
            if (!Inventory.Peek((byte)slot, out var prefab, out _))
            {
                log.LogInfo("[probe] F6: nothing in your hands or first pocket");
                return;
            }
            var look = Looks.OfItem(prefab, "Astra's hand (probe): " + prefab.gameObject.name);
            hand = astra.HoldItem(look, "rightHand", Vector(handGrip.Value, Vector3.zero), Quaternion.Euler(Vector(handTurn.Value, Vector3.zero)));
            log.LogInfo($"[probe] F6: {prefab.gameObject.name} in her right hand");
        }

        void ToggleBack()
        {
            if (back != null)
            {
                Drop(ref back);
                return;
            }
            Component prefab = null;
            if (!Inventory.Peek(Inventory.BackSlot, out prefab, out _))
                foreach (var entry in PeakWorld.Database())
                    if (PeakWorld.IsBackpack(entry.Value)) { prefab = entry.Value; break; }
            if (prefab == null)
            {
                log.LogInfo("[probe] F7: no backpack in PEAK's item list");
                return;
            }
            var look = Looks.OfItem(prefab, "Astra's back (probe): " + prefab.gameObject.name);
            back = astra.HoldItem(look, "chest", Vector(backGrip.Value, Vector3.zero), Quaternion.Euler(Vector(backTurn.Value, Vector3.zero)));
            log.LogInfo($"[probe] F7: {prefab.gameObject.name} on her back");
        }

        void Take()
        {
            if (!PeakWorld.Alone)
            {
                log.LogInfo("[probe] F8: not alone in this run: nothing taken");
                return;
            }
            // The item in your hands; with empty hands, the backpack on your back (with what is in it).
            int slot = Inventory.Selected >= 0 ? Inventory.Selected
                : Inventory.Peek(Inventory.BackSlot, out _, out _) ? Inventory.BackSlot : -1;
            if (slot < 0)
            {
                log.LogInfo("[probe] F8: nothing in your hands or on your back");
                return;
            }
            if (Inventory.Take((byte)slot, out var id, out var data))
            {
                bag.Add(new KeyValuePair<ushort, object>(id, data));
                log.LogInfo($"[probe] F8: took item {id} from slot {slot} (data {(data == null ? "none" : data.GetType().Name)}); bag={bag.Count}");
            }
            else log.LogInfo($"[probe] F8: could not take slot {slot}");
        }

        void Give()
        {
            if (!PeakWorld.Alone)
            {
                log.LogInfo("[probe] F9: not alone in this run: nothing given");
                return;
            }
            if (bag.Count == 0)
            {
                log.LogInfo("[probe] F9: the probe's bag is empty");
                return;
            }
            var last = bag[bag.Count - 1];
            int slot = Inventory.Give(last.Key, last.Value, toHands: true);
            if (slot >= 0)
            {
                bag.RemoveAt(bag.Count - 1);
                log.LogInfo($"[probe] F9: gave item {last.Key} into slot {slot}; bag={bag.Count}");
            }
            else log.LogInfo($"[probe] F9: no room for item {last.Key}");
        }

        void Dump()
        {
            var sb = new StringBuilder("id\tprefab\tname\tbackpack\n");
            int n = 0;
            foreach (var entry in PeakWorld.Database())
            {
                sb.Append(entry.Key).Append('\t').Append(entry.Value.gameObject.name).Append('\t')
                  .Append(PeakWorld.NameOf(entry.Value)).Append('\t').Append(PeakWorld.IsBackpack(entry.Value)).Append('\n');
                n++;
            }
            var path = Path.Combine(Paths.ConfigPath, "astra.peak.items.tsv");
            try
            {
                File.WriteAllText(path, sb.ToString());
                log.LogInfo($"[probe] F10: {n} items into {path}; missing names: {string.Join(", ", GameType.Missing)} | {string.Join(", ", Peak.MissingMethods)}");
            }
            catch (Exception e)
            {
                log.LogWarning($"[probe] F10: {e.Message}");
            }
        }

        static void Drop(ref HeldItem held)
        {
            var look = held.Item;
            held.Release();
            held = null;
            if (look != null) UnityEngine.Object.Destroy(look);
        }

        static string F(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0.00},{1:0.00},{2:0.00}", v.x, v.y, v.z);

        /// <summary>"x,y,z" in the invariant culture, else <paramref name="otherwise"/>.</summary>
        internal static Vector3 Vector(string text, Vector3 otherwise)
        {
            var parts = (text ?? "").Split(',');
            if (parts.Length != 3) return otherwise;
            var v = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || float.IsNaN(v[i]) || float.IsInfinity(v[i]))
                    return otherwise;
            return new Vector3(v[0], v[1], v[2]);
        }
    }
}
