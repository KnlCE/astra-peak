using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using BepInEx.Logging;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// PEAK through Astra Link (AstraPlugins <c>spec/games/link-v1.md</c>): what her AI may do here, and what
    /// it is told. The table that declares all of it is <c>[integration.link]</c> in <c>astra-gi.toml</c>,
    /// with its schemas in <c>astra/</c>; this class answers it. The same shape as Astra for Valheim's
    /// <c>ValheimLink</c>.
    /// <para><b>Off unless Astra turns it on.</b> The foundation connects only when Astra started PEAK with a
    /// link file for this integration, and Astra grants only what you switched on for the game. Without it
    /// nothing here runs (<see cref="GameLink"/>).</para>
    /// <para><b>What she may change, only alone.</b> Her tools here move HER or read your scout; none
    /// changes your run. Everything told to the AI is facts — names from the schemas' enums, numbers,
    /// booleans — never text from the game or from another player.</para>
    /// </summary>
    sealed class PeakLink
    {
        /// <summary>An affliction that rises by at least this share of the bar within half a second is a hurt.</summary>
        const float HurtShare = 0.10f;
        /// <summary>Between two <c>player_hurt</c> events at least this long, seconds.</summary>
        const float HurtEvery = 5f;
        /// <summary>A drop of at least this many metres, landed, is a fall (PEAK hurts from a fall of
        /// about 1.5 s in the air: some 11 m).</summary>
        const float FallHeight = 8f;
        /// <summary>The context is looked at this often, and sent only when it changed, seconds.</summary>
        const float ContextEvery = 1f;
        /// <summary>After a run starts or you come back to life, nothing counts as a hurt or a fall for
        /// this long, seconds: a new scout's afflictions and its first landing settle.</summary>
        const float SettleFor = 3f;

        /// <summary>The afflictions that come on in a moment (a hit, a fall, a bite, a sting) — never the slow
        /// ones (hunger, drowsiness, the weight you carry), which are not a hurt.</summary>
        static readonly PeakPlayer.Status[] Sudden =
        {
            PeakPlayer.Status.Injury, PeakPlayer.Status.Poison, PeakPlayer.Status.Cold, PeakPlayer.Status.Hot,
            PeakPlayer.Status.Thorns, PeakPlayer.Status.Spores, PeakPlayer.Status.Curse, PeakPlayer.Status.Crab,
            PeakPlayer.Status.Arrow, PeakPlayer.Status.Web, PeakPlayer.Status.Petrify, PeakPlayer.Status.FlyTrap,
        };

        enum State { Out, Alive, Dead }

        readonly GameLink link;
        readonly Orders orders;
        readonly HerBag bag;
        readonly ManualLogSource log;

        State state = State.Out;
        bool startPending;
        float settledAt;
        readonly float[] was = new float[15];
        float wasAt, lastHurt = -100, lastFell = -100;
        bool airborne;
        float top;
        int segment = -1, progress = -1;
        float nextContext;
        string lastContext;
        readonly HashSet<string> warnedStep = new HashSet<string>();

        public PeakLink(GameIntegration astra, Orders orders, HerBag bag, ManualLogSource log)
        {
            link = astra.Link;
            this.orders = orders;
            this.bag = bag;
            this.log = log;
            link.Tool("move", a => Her(() => Move(a.Str("to"))))
                .Tool("get_status", _ => InWorld(Status))
                .Tool("bag_contents", _ => InWorld(BagContents))
                .Tool("stop_work", _ => StopWork("asked"))
                .OnFrame(Step);
            link.StopWork += why => StopWork(why);
            // Her orders stand only while her AI may give them (Orders.Check); a switch turned off or the
            // session's end lifts them at once.
            orders.Allowed = () => link.Live && link.Grants.HasTool("move");
            link.GrantsChanged += g =>
            {
                if (!g.HasTool("move")) orders.Reset();
            };
            link.Ended += why =>
            {
                orders.Reset();
                log.LogInfo($"Astra Link for PEAK ended ({why})");
            };
        }

        /// <summary>The game is closing: say the session ended, if anything still carries it.</summary>
        public void Quit()
        {
            if (state != State.Out) link.Event("session_ended");
            state = State.Out;
        }

        // ---- her tools -------------------------------------------------------------------------------

        /// <summary>A tool that moves or turns her: only while you climb with her and she is drawn.</summary>
        static LinkResult Her(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!AstraSdk.Drawn) return LinkResult.Refuse(LinkRefusal.NotHolding);
            return act();
        }

        /// <summary>A tool that reads your scout: only while you are on the mountain.</summary>
        static LinkResult InWorld(System.Func<LinkResult> act) => Playing() ?? act();

        /// <summary>Null while you are on the mountain, alive; else the refusal that says why not.</summary>
        static LinkResult Playing()
        {
            if (!OnMountain) return LinkResult.Refuse(LinkRefusal.NotInWorld);
            if (PeakPlayer.IsDead) return LinkResult.Refuse(LinkRefusal.PlayerDead);
            if (PeakWorld.Paused) return LinkResult.Refuse(LinkRefusal.Busy);
            return null;
        }

        /// <summary>A run is on: your scout is on the mountain (not the airport, not a loading screen).</summary>
        static bool OnMountain => PeakPlayer.LocalCharacter != null && !PeakWorld.InAirport && !PeakWorld.Loading;

        /// <summary><c>move</c>: follow you, wait where she stands, or walk up to you.</summary>
        LinkResult Move(string to)
        {
            if (to != "follow" && to != "stay" && to != "come") return LinkResult.Refuse(LinkRefusal.BadArgs);
            var d = new LinkData().Set("doing", to);
            switch (to)
            {
                case "follow":
                    orders.Follow();
                    break;
                case "stay":
                    orders.Stay();
                    break;
                default:
                    orders.Come();
                    var feet = PeakPlayer.Center;
                    var gap = feet - orders.HerPosition;
                    d.Set("distance_m", Round1(new Vector3(gap.x, 0, gap.z).magnitude));
                    break;
            }
            return LinkResult.Done(d);
        }

        /// <summary>What she carries for you (<see cref="HerBag"/>) and what she does.</summary>
        LinkResult BagContents() => LinkResult.Done(new LinkData()
            .Set("count", bag.Count)
            .Set("free", bag.Free)
            .Set("task", Task));

        /// <summary>What she is doing for you (the results' <c>task</c> / <c>was</c>).</summary>
        string Task => orders.Current == Orders.Mode.Come ? "coming" : orders.Current == Orders.Mode.Stay ? "waiting" : "following";

        /// <summary>End what she does for you: she follows as usual. Her own work (stage 2: picking an item
        /// up, handing one over) ends here too.</summary>
        LinkResult StopWork(string why)
        {
            string task = Task;
            if (orders.Current != Orders.Mode.Follow)
            {
                orders.Follow();
                log.LogInfo($"Astra Link for PEAK: she stopped {task} ({why})");
            }
            return LinkResult.Done(new LinkData().Set("stopped", true).Set("was", task == "following" ? "nothing" : task));
        }

        // ---- reading the game ------------------------------------------------------------------------

        /// <summary>Your stamina, what your afflictions leave of the bar, and the two worst of them (a result
        /// holds at most 8 facts: link-v1.md section 6, the AI profile).</summary>
        static LinkResult Status()
        {
            int first = -1, second = -1;
            for (int i = 0; i < 15; i++)
            {
                float v = PeakPlayer.Affliction((PeakPlayer.Status)i);
                if (v < 0.01f) continue;
                if (first < 0 || v > PeakPlayer.Affliction((PeakPlayer.Status)first))
                {
                    second = first;
                    first = i;
                }
                else if (second < 0 || v > PeakPlayer.Affliction((PeakPlayer.Status)second))
                {
                    second = i;
                }
            }
            var d = new LinkData()
                .Set("stamina_pct", Pct(PeakPlayer.Stamina))
                .Set("stamina_max_pct", Pct(PeakPlayer.MaxStamina))
                .Set("worst_affliction", first < 0 ? "none" : Word((PeakPlayer.Status)first))
                .Set("passed_out", PeakPlayer.IsPassedOut)
                .Set("climbing", Climb());
            if (first >= 0) d.Set("worst_pct", Pct(PeakPlayer.Affliction((PeakPlayer.Status)first)));
            if (second >= 0)
                d.Set("second_affliction", Word((PeakPlayer.Status)second))
                    .Set("second_pct", Pct(PeakPlayer.Affliction((PeakPlayer.Status)second)));
            return LinkResult.Done(d);
        }

        /// <summary>What you hold on to: none, wall, rope or vine.</summary>
        static string Climb()
        {
            if (PeakPlayer.OnRope(out _) != null) return "rope";
            if (PeakPlayer.OnVine(out _) != null) return "vine";
            return PeakPlayer.OnWall(out _, out _) ? "wall" : "none";
        }

        /// <summary>An affliction's name in the schemas: PEAK's own, in snake case.</summary>
        internal static string Word(PeakPlayer.Status s) => s == PeakPlayer.Status.FlyTrap ? "fly_trap" : s.ToString().ToLowerInvariant();

        /// <summary>Your worst affliction (more than a twentieth of the bar), or "none".</summary>
        static string Worst()
        {
            float most = 0.05f;
            string worst = "none";
            for (int i = 0; i < 15; i++)
            {
                float v = PeakPlayer.Affliction((PeakPlayer.Status)i);
                if (v > most)
                {
                    most = v;
                    worst = Word((PeakPlayer.Status)i);
                }
            }
            return worst;
        }

        // ---- what happens: events, the context, quiet ------------------------------------------------

        /// <summary>Every frame while Link is connected, whether she is drawn or not.</summary>
        void Step()
        {
            bool mountain = OnMountain;
            bool dead = mountain && PeakPlayer.IsDead;
            link.Alone(mountain && PeakWorld.Alone);
            if (!mountain)
            {
                if (state != State.Out && !startPending) link.Event("session_ended");
                state = State.Out;
                startPending = false;
            }
            else if (!dead)
            {
                if (state == State.Out) Begin();
                else if (state == State.Dead)
                {
                    link.Event("player_revived");
                    Settle();
                }
                state = State.Alive;
            }
            else if (state == State.Alive)
            {
                link.Event("player_died");
                state = State.Dead;
            }
            // session_started is the one event worth waiting for: the frames Link connects in come before the
            // session is live. Once live it is sent or dropped, never "the run begins" long after it did.
            if (startPending && state != State.Out && link.Live)
            {
                link.Event("session_started");
                startPending = false;
            }
            // Quiet: she does not speak on her own in the airport, a loading screen or the pause menu.
            link.Quiet(state == State.Out || PeakWorld.Paused);
            if (state != State.Alive) return;
            try
            {
                Fell();
                Hurt();
                Goals();
                if (Time.unscaledTime >= nextContext)
                {
                    nextContext = Time.unscaledTime + ContextEvery;
                    SayContext();
                }
            }
            catch (System.Exception e)
            {
                // What the game is told may miss a frame; the session, quiet and "alone" above must not.
                if (warnedStep.Add(e.GetType().FullName + e.TargetSite)) log.LogWarning($"Astra Link for PEAK: telling Astra what happens failed this frame: {e}");
            }
        }

        /// <summary>Onto the mountain: a session starts, she follows, the parts already climbed are not news.</summary>
        void Begin()
        {
            orders.Reset();
            Settle();
            lastContext = null;
            nextContext = Time.unscaledTime + 2f;
            segment = PeakPlayer.Segment;
            progress = PeakPlayer.Progress(out _);
            startPending = true;
        }

        /// <summary>A new scout (onto the mountain, back to life): its afflictions and first landing are not news.</summary>
        void Settle()
        {
            settledAt = Time.time + SettleFor;
            airborne = false;
            wasAt = -1;
        }

        /// <summary>An affliction that came on in a moment (a hit, a bite, a sting, a burn): the one that rose
        /// most, by how much, and what the afflictions leave of your stamina bar.</summary>
        void Hurt()
        {
            float now = Time.time;
            if (wasAt < 0 || now < settledAt || now - wasAt > 0.5f)
            {
                for (int i = 0; i < 15; i++) was[i] = PeakPlayer.Affliction((PeakPlayer.Status)i);
                wasAt = now;
                return;
            }
            PeakPlayer.Status worst = PeakPlayer.Status.Injury;
            float rise = 0;
            foreach (var s in Sudden)
            {
                float r = PeakPlayer.Affliction(s) - was[(int)s];
                if (r > rise)
                {
                    rise = r;
                    worst = s;
                }
            }
            if (rise < HurtShare || now - lastHurt < HurtEvery || now - lastFell < 1f) return;
            lastHurt = now;
            wasAt = -1;
            link.Event("player_hurt", new LinkData()
                .Set("affliction", Word(worst))
                .Set("amount_pct", Pct(rise))
                .Set("stamina_max_pct", Pct(PeakPlayer.MaxStamina)));
        }

        /// <summary>A drop of <see cref="FallHeight"/> or more, when you land: not a climb, not a rope.</summary>
        void Fell()
        {
            float y = PeakPlayer.Center.y;
            if (!PeakPlayer.Grounded)
            {
                if (PeakPlayer.Climbing || Time.time < settledAt)
                {
                    airborne = false;
                    return;
                }
                top = airborne ? Mathf.Max(top, y) : y;
                airborne = true;
                return;
            }
            if (!airborne) return;
            airborne = false;
            float height = top - y;
            if (height < FallHeight) return;
            lastFell = Time.time;
            link.Event("player_fell", new LinkData().Set("height_m", Round1(height)));
        }

        /// <summary>A campfire reached (the run moves on to the mountain's next part), and the peak.</summary>
        void Goals()
        {
            int s = PeakPlayer.Segment;
            if (s > segment && segment >= 0)
                link.Event("goal_reached", new LinkData().Set("goal", "campfire").Set("biome", BiomeWord()));
            if (s >= 0) segment = s;
            int p = PeakPlayer.Progress(out int points);
            if (p > progress && progress >= -1 && points > 0 && p == points - 1)
                link.Event("goal_reached", new LinkData().Set("goal", "peak").Set("biome", BiomeWord()));
            if (p >= -1) progress = p;
        }

        /// <summary>The biome of the run's part in the schemas' words (PEAK's own, lowercased).</summary>
        static string BiomeWord()
        {
            var b = PeakPlayer.Biome;
            switch (b)
            {
                case "shore": case "tropics": case "roots": case "alpine": case "mesa": case "volcano":
                case "peak": case "swamp": case "temple": case "grasslands": case "ocean": case "skyblock": case "hell":
                    return b;
                default:
                    return "unknown";
            }
        }

        /// <summary>What the run is like now (the <c>context</c> schema), sent when it changed.</summary>
        void SayContext()
        {
            string biome = BiomeWord(), climb = Climb(), worst = Worst();
            int seg = Mathf.Clamp(PeakPlayer.Segment, 0, 6);
            int stamina = Pct(PeakPlayer.Stamina) / 10 * 10, max = Pct(PeakPlayer.MaxStamina) / 5 * 5;
            int height = Mathf.RoundToInt(PeakPlayer.Center.y / 10f) * 10;
            string key = $"{biome}|{seg}|{stamina}|{max}|{worst}|{climb}|{height}|{bag.Count}";
            if (key == lastContext) return;
            if (link.Context(new LinkData()
                    .Set("biome", biome)
                    .Set("segment", seg)
                    .Set("stamina_pct", stamina)
                    .Set("stamina_max_pct", max)
                    .Set("worst_affliction", worst)
                    .Set("climbing", climb)
                    .Set("height_m", height)
                    .Set("her_bag", bag.Count)))
                lastContext = key;
        }

        static int Pct(float share) => Mathf.Clamp(Mathf.RoundToInt(share * 100f), 0, 100);

        static double Round1(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0 : System.Math.Round(v, 1);
    }
}
