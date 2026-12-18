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
    /// <item>F6 — the look of the item in your hands (else your first pocket's) in her right hand (<see cref="HerLooks"/>, grips in <c>[Looks]</c>);</item>
    /// <item>F7 — the look of your backpack (else PEAK's plain one) on her back;</item>
    /// <item>F5 — (alone only) the item in your hands (with empty hands, your backpack) goes into the probe's
    /// bag, as PEAK takes eaten food;</item>
    /// <item>F9 — (alone only) the last item of the probe's bag back to you (into your hands, a backpack onto
    /// your back), with its data;</item>
    /// <item>F10 — PEAK's item list into <c>BepInEx/config/astra.peak.items.tsv</c>;</item>
    /// <item>F11, held while you climb a wall — (alone only) PEAK's helping hand pulls you to her right hand,
    /// only while it is above you within reach: a second at most, then not for 20 s.</item>
    /// <item>F2 — in the main menu, a solo game (as its own button); in the airport, the check-in kiosk starts a
    /// run (the first ascent), as its boarding pass does;</item>
    /// <item>F3 — on the mountain, the next hour of the light's measurement (23:00, 02:00, 12:00, 19:00, 06:00),
    /// set through PEAK's own <c>DayNightManager.SetTimeOfDay</c>. The sky's colours and the scene's ambient go
    /// into the log every two seconds (<see cref="PeakSky"/>).</item>
    /// </list>
    /// The same without keys (a machine where nothing may be typed into the game): commands written into
    /// <c>BepInEx/config/astra.peak.probe-commands.txt</c> (see <see cref="Commands"/>).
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
        static readonly GameType DayNightType = GameType.Find("DayNightManager");
        static readonly GameType KioskType = GameType.Find("AirportCheckInKiosk");
        static readonly System.Reflection.MethodInfo SetTimeM = Peak.Method(DayNightType, "SetTimeOfDay", true, typeof(float));
        static readonly System.Reflection.MethodInfo StartGameM = Peak.Method(KioskType, "StartGame", false, typeof(int));
        static readonly GameType MenuType = GameType.Find("MainMenu");
        static readonly System.Reflection.MethodInfo PlaySoloM = Peak.Method(MenuType, "PlaySoloClicked", false);
        static readonly float[] Hours = { 23f, 2f, 12f, 19f, 6f };
        int hour = -1;

        static readonly string[] StatusNames =
            { "injury", "hunger", "cold", "poison", "crab", "curse", "drowsy", "weight", "hot", "thorns", "spores", "web", "arrow", "petrify", "flytrap" };

        readonly GameIntegration astra;
        readonly ManualLogSource log;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigFile config;
        readonly ConfigEntry<KeyboardShortcut> handKey, backKey, takeKey, giveKey, dumpKey, helpKey, aroundKey, startKey, hourKey;
        readonly List<KeyValuePair<ushort, object>> bag = new List<KeyValuePair<ushort, object>>();
        readonly HerLooks looks;
        float nextLine, nextReload;
        DateTime configWritten;
        Vector3 lastClimb;
        GameObject grabPoint;
        bool helping;

        public Probe(GameIntegration astra, HerLooks looks, ConfigFile config, ManualLogSource log)
        {
            this.astra = astra;
            this.looks = looks;
            this.log = log;
            this.config = config;
            enabled = config.Bind("Probe", "Enabled", false, "The measurement (docs/PROBE.md): logs the run and enables the probe's keys. Off for play.");
            handKey = config.Bind("Probe", "HandKey", new KeyboardShortcut(KeyCode.F6), "Her right hand: the look of the item in yours.");
            backKey = config.Bind("Probe", "BackKey", new KeyboardShortcut(KeyCode.F7), "Her back: the look of your backpack.");
            takeKey = config.Bind("Probe", "TakeKey", new KeyboardShortcut(KeyCode.F5), "Alone only: the item in your hands into the probe's bag. Not F8: that is the foundation's own show/hide key ([General] Toggle).");
            giveKey = config.Bind("Probe", "GiveKey", new KeyboardShortcut(KeyCode.F9), "Alone only: the probe bag's last item back into your hands.");
            dumpKey = config.Bind("Probe", "DumpKey", new KeyboardShortcut(KeyCode.F10), "PEAK's item list into BepInEx/config/astra.peak.items.tsv.");
            helpKey = config.Bind("Probe", "HelpKey", new KeyboardShortcut(KeyCode.F11), "Alone only, held while you climb: PEAK's helping hand (EnviroGrab) pulls you to her right hand.");
            aroundKey = config.Bind("Probe", "AroundKey", new KeyboardShortcut(KeyCode.F4), "Every collider around her (name, kind, trigger, layer, size) into the log: what she is stuck in.");
            startKey = config.Bind("Probe", "StartKey", new KeyboardShortcut(KeyCode.F2), "In the airport: the check-in kiosk starts a run (the first ascent).");
            hourKey = config.Bind("Probe", "HourKey", new KeyboardShortcut(KeyCode.F3), "On the mountain: the next hour of the light's measurement (23, 2, 12, 19, 6).");
        }

        /// <summary>The measurement is on ([Probe] Enabled).</summary>
        public bool On => enabled.Value;

        public void Frame()
        {
            ReloadWhenEdited();
            if (!enabled.Value) return;
            helping = helpKey.Value.IsPressed();
            if (handKey.Value.IsDown()) ToggleHand();
            if (backKey.Value.IsDown()) ToggleBack();
            if (takeKey.Value.IsDown()) Take();
            if (giveKey.Value.IsDown()) Give();
            if (dumpKey.Value.IsDown()) Dump();
            if (aroundKey.Value.IsDown()) Around();
            if (startKey.Value.IsDown()) StartRun();
            if (hourKey.Value.IsDown()) NextHour();
            Commands();
            LogClimb();
            if (Time.unscaledTime >= nextLine)
            {
                nextLine = Time.unscaledTime + 2f;
                log.LogInfo("[probe] " + Line());
                if (PeakSky.Cycle) log.LogInfo("[sky] " + SkyLine());
            }
        }

        void StartRun()
        {
            // In the main menu: a solo game, as its own button does (MainMenu.PlaySoloClicked).
            var menu = MenuType.ClrType != null ? UnityEngine.Object.FindObjectOfType(MenuType.ClrType) : null;
            if (menu != null)
            {
                Peak.Call<object>(PlaySoloM, menu, null);
                log.LogInfo("[probe] start: the main menu starts a solo game");
                return;
            }
            var kiosk = KioskType.ClrType != null ? UnityEngine.Object.FindObjectOfType(KioskType.ClrType) : null;
            if (kiosk == null)
            {
                log.LogInfo("[probe] start: no check-in kiosk here (not the airport)");
                return;
            }
            Peak.Call<object>(StartGameM, kiosk, null, 0);
            log.LogInfo("[probe] start: the kiosk starts the first ascent");
        }

        /// <summary>
        /// The probe's commands from a file instead of keys (a stand with no input to the game):
        /// <c>BepInEx/config/astra.peak.probe-commands.txt</c>, run once each time the file is written, a
        /// command a line: <c>start</c> (as F2), <c>hour 23.5</c> (that hour), <c>face</c> (your scout looks at
        /// her chest), <c>look 90 -10</c> (your scout's look: yaw and pitch, degrees).
        /// </summary>
        void Commands()
        {
            if (Time.unscaledTime < nextCommands) return;
            nextCommands = Time.unscaledTime + 0.5f;
            var path = Path.Combine(Paths.ConfigPath, "astra.peak.probe-commands.txt");
            try
            {
                var at = File.GetLastWriteTimeUtc(path);
                if (!File.Exists(path) || at == commandsAt) return;
                commandsAt = at;
                foreach (var line in File.ReadAllLines(path))
                {
                    var w = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (w.Length == 0) continue;
                    float F(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
                    log.LogInfo("[probe] command: " + line.Trim());
                    switch (w[0])
                    {
                        case "start": StartRun(); break;
                        case "hour": SetHour(F(1)); break;
                        case "face": FaceHer(); break;
                        case "look": Look(new Vector2(F(1), F(2))); break;
                        default: log.LogInfo("[probe] command not known: " + w[0]); break;
                    }
                }
            }
            catch (Exception e)
            {
                log.LogInfo("[probe] commands: " + e.Message);
            }
        }

        float nextCommands;
        DateTime commandsAt;
        static readonly System.Reflection.FieldInfo LookValues = CharacterDataType.ClrType?.GetField("lookValues");

        void SetHour(float h)
        {
            if (!PeakSky.Cycle)
            {
                log.LogInfo("[probe] hour: no day-night cycle here");
                return;
            }
            Peak.Call<object>(SetTimeM, null, null, h);
            log.LogInfo(string.Format(CultureInfo.InvariantCulture, "[probe] hour: set to {0:F2}", h));
        }

        /// <summary>Your scout looks at her chest (PEAK's look: yaw, then pitch up).</summary>
        void FaceHer()
        {
            var c = CharacterType.Static<object>("localCharacter");
            if (c == null || !astra.TryBone("chest", out var chest, out _))
            {
                log.LogInfo("[probe] face: no scout or no picture of her");
                return;
            }
            var d = chest - Center.Get(c);
            if (d.sqrMagnitude < 1e-4f) return;
            Look(new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, Mathf.Asin(Mathf.Clamp(d.y / d.magnitude, -1f, 1f)) * Mathf.Rad2Deg));
        }

        void Look(Vector2 yawPitch)
        {
            var data = Data.Get(CharacterType.Static<object>("localCharacter"));
            if (data == null || LookValues == null)
            {
                log.LogInfo("[probe] look: no scout");
                return;
            }
            LookValues.SetValue(data, new Vector2(yawPitch.x, Mathf.Clamp(yawPitch.y, -85f, 85f)));
            log.LogInfo(string.Format(CultureInfo.InvariantCulture, "[probe] look: yaw {0:F0} pitch {1:F0}", yawPitch.x, yawPitch.y));
        }

        void NextHour()
        {
            if (!PeakSky.Cycle)
            {
                log.LogInfo("[probe] hour: no day-night cycle here (not on the mountain)");
                return;
            }
            hour = (hour + 1) % Hours.Length;
            Peak.Call<object>(SetTimeM, null, null, Hours[hour]);
            log.LogInfo(string.Format(CultureInfo.InvariantCulture, "[probe] hour: set to {0:00}:00", Hours[hour]));
        }

        /// <summary>The sky PEAK lights its mountain with, as the colour it set and as the vector the shaders
        /// read, and the scene's ambient: for the measurement of her ambient (<see cref="PeakSky"/>).</summary>
        static string SkyLine()
        {
            var inst = DayNightType.Static<object>("instance");
            float time = inst != null ? DayNightType.Member<float>("timeOfDay").Get(inst) : -1f;
            string C(Color c) => string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}", c.r, c.g, c.b);
            string V(string name) { var v = Shader.GetGlobalVector(name); return string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}", v.x, v.y, v.z); }
            var dim = PeakSky.Dimming();
            return string.Format(CultureInfo.InvariantCulture, "hour {0:F2}: top {1} (vector {2}), mid {3} (vector {4}), bottom {5} (vector {6}); against noon {7}; scene ambient {8} ({9})",
                time, C(PeakSky.TopColour), V("SkyTopColor"), C(PeakSky.MidColour), V("SkyMidColor"), C(PeakSky.BottomColour), V("SkyBottomColor"),
                dim is Vector3 d ? string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}", d.x, d.y, d.z) : "unread",
                C(RenderSettings.ambientLight), RenderSettings.ambientMode);
        }

        /// <summary>
        /// Every collider within <see cref="AroundRadius"/> of her body (a capsule from her chest down to about her
        /// feet), triggers included, nearest first: its object (and parent), its kind, whether it is a trigger, its
        /// layer and its size. For a stand that sees her stuck: which of them is in her way, and whether the scout
        /// would walk through it (a trigger, or a layer not in GroundLayers).
        /// </summary>
        void Around()
        {
            if (!astra.TryBone("chest", out var chest, out _))
            {
                log.LogInfo("[probe] around her: no picture of her (her chest is not known)");
                return;
            }
            var feet = chest + Vector3.down * AroundDown;
            var found = Physics.OverlapCapsule(feet, chest, AroundRadius, ~0, QueryTriggerInteraction.Collide);
            var sb = new StringBuilder();
            sb.Append(string.Format(CultureInfo.InvariantCulture, "[probe] around her at ({0:F1}, {1:F1}, {2:F1}): {3} collider(s)", feet.x, feet.y, feet.z, found.Length));
            Array.Sort(found, (a, b) => Gap(a, feet, chest).CompareTo(Gap(b, feet, chest)));
            for (int i = 0; i < found.Length && i < AroundMost; i++)
            {
                var c = found[i];
                var parent = c.transform.parent;
                var size = c.bounds.size;
                sb.Append(string.Format(CultureInfo.InvariantCulture, "\n  {0:F2} m  '{1}'{2}  {3}{4}  layer {5}  size {6:F1}x{7:F1}x{8:F1}{9}",
                    Gap(c, feet, chest), c.name, parent != null ? " in '" + parent.name + "'" : "", c.GetType().Name,
                    c.isTrigger ? " TRIGGER" : "", LayerMask.LayerToName(c.gameObject.layer), size.x, size.y, size.z,
                    c.attachedRigidbody != null ? "  rigidbody" : ""));
            }
            log.LogInfo(sb.ToString());
        }

        const float AroundRadius = 0.8f, AroundDown = 1.1f;
        const int AroundMost = 16;

        /// <summary>How far a collider's nearest point lies from the segment feet–chest.</summary>
        static float Gap(Collider c, Vector3 feet, Vector3 chest)
        {
            var mid = (feet + chest) * 0.5f;
            var near = c.ClosestPointOnBounds(mid);
            var axis = chest - feet;
            float s = Mathf.Clamp01(Vector3.Dot(near - feet, axis) / Mathf.Max(axis.sqrMagnitude, 1e-4f));
            return (near - (feet + axis * s)).magnitude;
        }

        /// <summary>
        /// While the help key is held, you climb and you are alone: PEAK's own helping hand — what its
        /// <c>EnviroHelpingHand</c> does to a scout below a grab point — with her right hand as the point (or,
        /// without a picture of her, 1.5 m above you): <c>CharacterGrabbing.EnviroGrab(point, 70)</c> each
        /// physics step, which drags your scout toward it and stops your fall, as a friend's hand does.
        /// </summary>
        public void FixedFrame()
        {
            if (!enabled.Value || !helping)
            {
                helpSaid = null;
                return;
            }
            if (!PeakWorld.Alone)
            {
                SayHelp("not alone in this run: no help");
                return;
            }
            var c = CharacterType.Static<object>("localCharacter");
            var d = Data.Get(c);
            if (d == null || !IsClimbing.Get(d))
            {
                SayHelp("you are not on a wall: no help (a rope or a vine is not one)");
                return;
            }
            var you = Center.Get(c);
            // Only HER hand, above you and within reach (2026-12-11: a pull from nowhere, or from
            // below, is a cheat), for HelpPull seconds, then not again for HelpRest.
            if (!astra.TryBone("rightHand", out var point, out _) || point.y < you.y + 0.1f || (point - you).magnitude > HelpReach)
            {
                SayHelp("her hand is not above you within reach: no help");
                return;
            }
            float now = Time.time;
            if (now > helpUntil && now < helpUntil + HelpRest)
            {
                SayHelp("her hand rests after a pull: no help yet");
                return;
            }
            if (now > helpUntil) helpUntil = now + HelpPull;
            SayHelp("pulling you to her right hand");
            if (grabPoint == null) grabPoint = new GameObject("Astra's helping hand (probe)");
            grabPoint.transform.position = point;
            if (!Peak.Run(EnviroGrabM, Grabbing.Get(Refs.Get(c)), grabPoint, 70f)) SayHelp("PEAK's EnviroGrab is not there: no help");
        }

        string helpSaid;
        float helpUntil = -100f;
        const float HelpPull = 1f, HelpRest = 20f, HelpReach = 2.5f;

        // One line for each new state of the help key while it is held.
        void SayHelp(string what)
        {
            if (what == helpSaid) return;
            helpSaid = what;
            log.LogInfo("[probe] help: " + what);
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
            // The facts Link's events and context stand on: the mountain's part, dead / passed out, your height.
            sb.Append(" seg=").Append(PeakPlayer.Segment).Append(" dead=").Append(PeakPlayer.IsDead).Append(" out=").Append(PeakPlayer.IsPassedOut)
              .Append(" max=").Append(PeakPlayer.MaxStamina.ToString("0.00", CultureInfo.InvariantCulture))
              .Append(" y=").Append(PeakPlayer.Center.y.ToString("0.0", CultureInfo.InvariantCulture))
              .Append(" biome=").Append(PeakPlayer.Biome).Append(" prog=").Append(PeakPlayer.Progress(out int points)).Append('/').Append(points)
              .Append(" grounded=").Append(PeakPlayer.Grounded).Append(" paused=").Append(PeakWorld.Paused).Append(" loading=").Append(PeakWorld.Loading);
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
            if (looks.InHand != null)
            {
                looks.Hand(null);
                return;
            }
            int slot = Inventory.Selected >= 0 ? Inventory.Selected : 0;
            if (!Inventory.Peek((byte)slot, out var prefab, out _))
            {
                log.LogInfo("[probe] F6: nothing in your hands or first pocket");
                return;
            }
            looks.Hand(prefab);
            log.LogInfo($"[probe] F6: {prefab.gameObject.name} in her right hand");
        }

        void ToggleBack()
        {
            if (looks.OnBack != null)
            {
                looks.Back(null);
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
            looks.Back(prefab);
            log.LogInfo($"[probe] F7: {prefab.gameObject.name} on her back");
        }

        void Take()
        {
            if (!PeakWorld.Alone)
            {
                log.LogInfo("[probe] take: not alone in this run: nothing taken");
                return;
            }
            // The item in your hands; with empty hands, the backpack on your back (with what is in it).
            int slot = Inventory.Selected >= 0 ? Inventory.Selected
                : Inventory.Peek(Inventory.BackSlot, out _, out _) ? Inventory.BackSlot : -1;
            if (slot < 0)
            {
                log.LogInfo("[probe] take: nothing in your hands or on your back");
                return;
            }
            if (Inventory.Take((byte)slot, out var id, out var data))
            {
                bag.Add(new KeyValuePair<ushort, object>(id, data));
                log.LogInfo($"[probe] take: took item {id} from slot {slot} (data {(data == null ? "none" : data.GetType().Name)}); bag={bag.Count}");
                ShowBag();
            }
            else log.LogInfo($"[probe] take: could not take slot {slot}");
        }

        void Give()
        {
            if (!PeakWorld.Alone)
            {
                log.LogInfo("[probe] give: not alone in this run: nothing given");
                return;
            }
            if (bag.Count == 0)
            {
                log.LogInfo("[probe] give: the probe's bag is empty");
                return;
            }
            var last = bag[bag.Count - 1];
            int slot = Inventory.Give(last.Key, last.Value, toHands: true);
            if (slot >= 0)
            {
                bag.RemoveAt(bag.Count - 1);
                log.LogInfo($"[probe] give: gave item {last.Key} into slot {slot}; bag={bag.Count}");
                ShowBag();
            }
            else log.LogInfo($"[probe] give: no room for item {last.Key}");
        }

        // What the probe's bag holds, on her: its last backpack on her back, its last other item in her hand.
        void ShowBag()
        {
            Component back = null, hand = null;
            foreach (var entry in bag)
            {
                var prefab = PeakWorld.Prefab(entry.Key);
                if (prefab == null) continue;
                if (PeakWorld.IsBackpack(prefab)) back = prefab;
                else hand = prefab;
            }
            looks.Back(back);
            looks.Hand(hand);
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
