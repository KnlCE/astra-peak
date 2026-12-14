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
    /// <para><b>What she may change, only alone.</b> Most of her tools move HER or read your scout. Three change
    /// your run (<c>danger = "game"</c>): <c>take</c> and <c>give</c> move an item between your pockets and her
    /// bag (<see cref="HerBag"/>), <c>pick_up</c> sends her for an item on the ground. They run only when you
    /// asked, in a run you are alone in, with "She may act in the game" on (link-v1.md §5 "Actions in the
    /// game"), and her errand ends the moment any of that stops holding. Everything told to the AI is facts —
    /// words from the schemas' enums, numbers, booleans — never text from the game or from another
    /// player.</para>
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

        /// <summary>She hands an item over, or takes one, from this close to you: flat metres, and up or down.</summary>
        const float HandReach = 6f, HandRise = 3.5f;
        /// <summary>She goes for an item on the ground this far from her at most (flat metres), this much up or
        /// down, and never further than <see cref="FetchFromYou"/> from you.</summary>
        const float FetchReach = 15f, FetchRise = 3f, FetchFromYou = 25f;
        /// <summary>A named item further than she may go, but within this, is too far rather than not there.</summary>
        const float SeenReach = 40f;

        readonly GameLink link;
        readonly Cues cues;
        readonly Orders orders;
        readonly HerBag bag;
        readonly HerWork work;
        readonly HerLooks looks;
        readonly System.Func<bool> herClimbing;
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

        public PeakLink(GameIntegration astra, Orders orders, HerBag bag, HerWork work, HerLooks looks, System.Func<bool> herClimbing, ManualLogSource log)
        {
            link = astra.Link;
            cues = astra.Cues;
            this.orders = orders;
            this.bag = bag;
            this.work = work;
            this.looks = looks;
            this.herClimbing = herClimbing;
            this.log = log;
            link.Tool("move", a => Her(() => Move(a.Str("to"))))
                .Tool("get_status", _ => InWorld(Status))
                .Tool("player_items", _ => InWorld(PlayerItems))
                .Tool("bag_contents", _ => InWorld(BagContents))
                .Tool("take", a => Game(() => Take(a.Str("item"))))
                .Tool("give", a => Game(() => Give(a.Str("item"))))
                .Tool("pick_up", a => Game(() => PickUp(a.Str("item"))))
                .Tool("stop_work", _ => StopWork("asked"))
                .OnFrame(Step);
            link.StopWork += why => StopWork(why);
            // What she carries is yours: once her AI can no longer give it back (the session's end, "She may act
            // in the game" off, the connection lost), she gives it back herself (Frame).
            link.StopWork += why => GiveBackLater(why);
            // Her orders stand only while her AI may give them (Orders.Check); a switch turned off or the
            // session's end lifts them at once.
            orders.Allowed = () => link.Live && link.Grants.HasTool("move");
            link.GrantsChanged += g =>
            {
                if (!g.HasTool("move")) orders.Reset();
            };
            link.Ended += why =>
            {
                // Work never outlives its permission; with the session gone there is nobody to tell.
                if (work.Active) EndWork("stopped", tell: false);
                work.Clear();
                orders.Reset();
                log.LogInfo($"Astra Link for PEAK ended ({why})");
                GiveBackLater("ended");
            };
        }

        /// <summary>Her bag waits to go back to you (<see cref="Frame"/>), and when it is next tried.</summary>
        bool giveBack;
        float giveBackAt;
        /// <summary>A give-back that could not place everything tries again after this long, doubled each time
        /// up to <see cref="GiveBackMost"/>, seconds; said in the log on its first failure only.</summary>
        const float GiveBackFirst = 2f, GiveBackMost = 30f;
        float giveBackWait;
        bool toldStuck;
        /// <summary>What does not fit in your pockets is put down this far in front of you, metres, and this high.</summary>
        const float DropAhead = 0.8f, DropUp = 0.4f;

        void GiveBackLater(string why)
        {
            if (bag.Count == 0 || giveBack) return;
            giveBack = true;
            giveBackAt = 0;
            giveBackWait = GiveBackFirst;
            toldStuck = false;
            log.LogInfo($"Astra Link for PEAK: her AI can no longer give your things back ({why}): she gives back the {bag.Count} she carries");
        }

        /// <summary>
        /// Every frame, Link or not (<c>Plugin.Update</c>): a give-back that waits (<see cref="GiveBackLater"/>)
        /// is done once you are on the mountain, alive and alone — each thing into a free slot of yours (a
        /// backpack onto your back), what does not fit put down at your feet, all with its data. If her AI may act
        /// again first, she keeps them: it can give them. A new run clears her bag anyway (<see cref="HerBag.Check"/>).
        /// </summary>
        public void Frame()
        {
            if (!giveBack) return;
            if (bag.Count == 0 || link.Acts)
            {
                giveBack = false;
                return;
            }
            if (Time.unscaledTime < giveBackAt || Playing() != null || !PeakWorld.Alone) return;
            var cam = Camera.main; // your view: what is put down lands where you look
            var fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var side = Vector3.Cross(Vector3.up, fwd);
            // Put down only while you stand on the ground: on a wall, a rope or mid-jump the spot in front of you
            // is rock or a drop, and the thing would be lost. Into your slots in any case.
            bool canPutDown = PeakPlayer.Grounded && !PeakPlayer.Climbing;
            for (int i = bag.Count - 1; i >= 0; i--)
            {
                var thing = bag.At(i);
                var prefab = thing.Prefab;
                string to;
                if (prefab != null && Inventory.HasRoomFor(prefab) && Inventory.Give(thing.Number, thing.Data, toHands: false) >= 0)
                    to = "your pockets";
                else if (canPutDown && PeakWorld.Drop(thing.Number, thing.Data, PeakPlayer.Center + fwd * DropAhead + side * (0.4f * (i - 1.5f)) + Vector3.up * DropUp))
                    to = "the ground at your feet";
                else
                {
                    if (!toldStuck) log.LogWarning($"Astra Link for PEAK: she could not give back {thing.Id}: no free slot, and {(canPutDown ? "it could not be put down" : "you are not on the ground to put it down by")}");
                    continue; // tried again later (giveBackWait)
                }
                bag.RemoveAt(i);
                log.LogInfo($"Astra Link for PEAK: she gave back {thing.Id} into {to}; her bag {bag.Count}/{HerBag.Places}");
            }
            if (bag.Count == 0)
            {
                giveBack = false;
                return;
            }
            toldStuck = true;
            if (!canPutDown)
            {
                giveBackAt = Time.unscaledTime + GiveBackFirst; // waiting for you to stand on the ground: no backing off
                return;
            }
            giveBackAt = Time.unscaledTime + giveBackWait;
            giveBackWait = Mathf.Min(giveBackWait * 2, GiveBackMost);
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

        /// <summary>
        /// A <c>danger = "game"</c> tool: it changes your run (your pockets, the items on the mountain). Only
        /// while you are on the mountain, alone in the run (link-v1.md §5: Astra checks it too, and the game
        /// holds the line itself), with "She may act in the game" granted, and with her drawn beside you.
        /// </summary>
        LinkResult Game(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!PeakWorld.Alone) return LinkResult.Refuse(LinkRefusal.NotAlone);
            if (!link.Acts) return LinkResult.Refuse(LinkRefusal.Busy);
            if (!AstraSdk.Drawn || !orders.HerPlaced) return LinkResult.Refuse(LinkRefusal.NotHolding);
            return act();
        }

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
            // A new ask replaces her errand; this call's result says what she does now.
            if (work.Active) EndWork("stopped", tell: false);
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

        /// <summary>What she carries for you (<see cref="HerBag"/>), each thing by its word, and what she does.</summary>
        LinkResult BagContents()
        {
            var d = new LinkData()
                .Set("count", bag.Count)
                .Set("free", bag.Free)
                .Set("task", Task);
            for (int i = 0; i < bag.Count; i++) d.Set("item_" + (i + 1), bag.At(i).Word);
            return LinkResult.Done(d);
        }

        /// <summary>What you carry: each pocket's item and your back's, by their words, and which of those slots
        /// is in your hands (the item is in that slot's field; "none": your hands are empty). The slot, not the
        /// item word again: five item lists did not fit the catalogue's 4096-byte limit on a result schema.</summary>
        static LinkResult PlayerItems()
        {
            var d = new LinkData();
            for (byte s = 0; s < Inventory.BackSlot; s++) d.Set("pocket_" + (s + 1), WordIn(s));
            d.Set("back", WordIn(Inventory.BackSlot));
            d.Set("hands", Hands());
            return LinkResult.Done(d);
        }

        /// <summary>The slot in your hands as player_items names it: pocket_1..3 or back, "none" when no slot is
        /// selected or the selected one is empty.</summary>
        static string Hands()
        {
            int slot = Inventory.Selected;
            if (slot < 0 || !Inventory.Peek((byte)slot, out _, out _)) return "none";
            return slot == Inventory.BackSlot ? "back" : "pocket_" + (slot + 1);
        }

        static string WordIn(byte slot) => Inventory.Peek(slot, out var prefab, out _) ? Items.Word(prefab) : "none";

        /// <summary>
        /// <c>take</c>: an item of yours into her bag, with its data (what is left of food, a rope's length, what
        /// is in a backpack), the way PEAK takes eaten food out of your pockets. The one her AI names (from your
        /// hands first, then your pockets, then your back); unnamed, the one in your hands, else the backpack on
        /// your back. What she carries weighs nothing on you.
        /// </summary>
        LinkResult Take(string word)
        {
            int slot = Yours(word);
            if (slot < 0 || !Inventory.Peek((byte)slot, out var prefab, out _)) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            if (bag.Free == 0) return LinkResult.Refuse(LinkRefusal.BagFull);
            bool backpack = PeakWorld.IsBackpack(prefab);
            if (backpack && bag.HasBackpack) return LinkResult.Refuse(LinkRefusal.LimitReached); // her back holds one
            if (!NearYou()) return LinkResult.Refuse(LinkRefusal.TooFar);
            string from = slot == Inventory.Selected ? "hands" : slot == Inventory.BackSlot ? "back" : "pocket";
            if (!Inventory.Take((byte)slot, out var number, out var data)) return LinkResult.Refuse(LinkRefusal.Failed);
            bag.Add(number, data);
            looks?.Flash(prefab);
            cues.Trigger("take");
            log.LogInfo($"Astra Link for PEAK: she took {Items.IdOf(prefab)} from your {from}; her bag {bag.Count}/{HerBag.Places}");
            return LinkResult.Done(new LinkData()
                .Set("item", Items.Word(prefab))
                .Set("from", from)
                .Set("in_bag", bag.Count)
                .Set("free", bag.Free));
        }

        /// <summary>Your slot holding what her AI names (hands, pockets, back), or -1. Unnamed: your hands, else your back.</summary>
        static int Yours(string word)
        {
            int hands = Inventory.Selected;
            if (word == null)
            {
                if (hands >= 0 && Inventory.Peek((byte)hands, out _, out _)) return hands;
                return Inventory.Peek(Inventory.BackSlot, out _, out _) ? Inventory.BackSlot : -1;
            }
            if (hands >= 0 && Inventory.Peek((byte)hands, out var held, out _) && Items.Is(held, word)) return hands;
            for (byte s = 0; s <= Inventory.BackSlot; s++)
                if (Inventory.Peek(s, out var prefab, out _) && Items.Is(prefab, word)) return s;
            return -1;
        }

        /// <summary>
        /// <c>give</c>: a thing from her bag back to you, with its data, the way PEAK puts a picked-up item in
        /// your pockets (into your hands unless you are climbing; a backpack onto your back). The last one her AI
        /// names; unnamed, the last thing she took.
        /// </summary>
        LinkResult Give(string word)
        {
            int i = bag.Find(word);
            if (i < 0) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            var thing = bag.At(i);
            var prefab = thing.Prefab;
            if (prefab == null) return LinkResult.Refuse(LinkRefusal.Failed);
            if (!Inventory.HasRoomFor(prefab)) return LinkResult.Refuse(LinkRefusal.LimitReached); // your pockets are full
            if (!NearYou()) return LinkResult.Refuse(LinkRefusal.TooFar);
            int slot = Inventory.Give(thing.Number, thing.Data, toHands: true);
            if (slot < 0) return LinkResult.Refuse(LinkRefusal.LimitReached);
            bag.RemoveAt(i);
            cues.Trigger("give");
            string to = slot == Inventory.BackSlot ? "back" : slot == Inventory.Selected ? "hands" : "pocket";
            log.LogInfo($"Astra Link for PEAK: she gave you {thing.Id} into your {to}; her bag {bag.Count}/{HerBag.Places}");
            return LinkResult.Done(new LinkData()
                .Set("item", thing.Word)
                .Set("to", to)
                .Set("left_in_bag", bag.Count));
        }

        /// <summary>
        /// <c>pick_up</c>: she goes for an item on the ground — the nearest of what her AI names, else the nearest
        /// of any — and puts it into her bag through the game, as you would pick it up. It answers as soon as she
        /// sets off; <c>work_ended</c> says how it went.
        /// </summary>
        LinkResult PickUp(string word)
        {
            if (herClimbing()) return LinkResult.Refuse(LinkRefusal.Busy); // on the rock: her hands are taken
            if (bag.Free == 0) return LinkResult.Refuse(LinkRefusal.BagFull);
            var her = orders.HerPosition;
            var item = Nearest(word, her, FetchReach, FetchRise, out _);
            if (item == null)
            {
                Nearest(word, her, SeenReach, 50f, out bool seen);
                return LinkResult.Refuse(seen ? LinkRefusal.TooFar : LinkRefusal.UnknownTarget);
            }
            var picked = PeakWorld.PickedAs(item);
            if (PeakWorld.IsBackpack(picked) && bag.HasBackpack) return LinkResult.Refuse(LinkRefusal.LimitReached);
            orders.Follow(); // a "stay" before it: when she has it, she follows you again
            if (work.Active) EndWork("stopped", tell: false); // a new errand replaces the old; this result says so
            work.Fetch(item);
            log.LogInfo($"Astra Link for PEAK: she goes for {Items.IdOf(picked)}, {Flat(item.transform.position - her):0.0} m away");
            return LinkResult.Done(new LinkData()
                .Set("started", true)
                .Set("item", Items.Word(picked))
                .Set("distance_m", Round1(Flat(item.transform.position - her))));
        }

        /// <summary>The nearest item on the ground her AI names (null: any) within <paramref name="reach"/> flat
        /// metres of her and <paramref name="rise"/> up or down, and within <see cref="FetchFromYou"/> of you.
        /// <paramref name="any"/>: one was there at all (outside those limits too).</summary>
        static Component Nearest(string word, Vector3 her, float reach, float rise, out bool any)
        {
            any = false;
            Component best = null;
            float bestD = float.MaxValue;
            var you = PeakPlayer.Center;
            foreach (var item in PeakWorld.GroundItems(her, reach + rise))
            {
                if (!Items.Is(PeakWorld.PickedAs(item), word)) continue;
                any = true;
                var gap = item.transform.position - her;
                float d = Flat(gap);
                if (d > reach || Mathf.Abs(gap.y) > rise || Flat(item.transform.position - you) > FetchFromYou) continue;
                if (d < bestD)
                {
                    bestD = d;
                    best = item;
                }
            }
            return best;
        }

        /// <summary>She stands close enough to you to hand an item over.</summary>
        bool NearYou()
        {
            var gap = PeakPlayer.Center - orders.HerPosition;
            return Flat(gap) <= HandReach && Mathf.Abs(gap.y) <= HandRise;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        /// <summary>Every frame of her errand: the item picked up once she stands by it, or the errand ended
        /// (the item gone, no way to it, out of time).</summary>
        void WorkFrame()
        {
            if (work.Lost)
            {
                EndWork("nothing_left"); // the item left the run before she got there
                return;
            }
            if (!work.Active)
            {
                if (work.Arrived || work.Blocked) work.Clear(); // the item left the run under her
                return;
            }
            var item = work.Target;
            if (PeakWorld.StateOf(item) != 0)
            {
                EndWork("nothing_left"); // somebody else's now, or gone
                return;
            }
            if (work.Blocked || work.Expired)
            {
                EndWork("too_far");
                return;
            }
            if (!work.Arrived) return;
            if (bag.Free == 0)
            {
                EndWork("bag_full");
                return;
            }
            var picked = PeakWorld.PickedAs(item);
            if (PeakWorld.IsBackpack(picked) && bag.HasBackpack)
            {
                EndWork("bag_full"); // her back holds one, and she took one on the way
                return;
            }
            ushort number = PeakWorld.IdOf(picked);
            var data = PeakWorld.DataOf(item);
            // PEAK's own pickup: the item into the pockets with its data, then out of the run through the network
            // (the host's to do; alone, that is you).
            if (!PeakWorld.DestroyNetworked(item.gameObject))
            {
                EndWork("failed");
                return;
            }
            bag.Add(number, data);
            // In her hand: PEAK's own prefab of it, not the item just picked up, which the game destroys now.
            looks?.Flash(PeakWorld.Prefab(number) ?? picked);
            cues.Trigger("pick_up");
            EndWork("done", progress: 1);
        }

        /// <summary>Her errand is over: Astra hears why (<c>work_ended</c>) unless the call that ended it says so itself.</summary>
        void EndWork(string reason, bool tell = true, int progress = 0)
        {
            var what = work.Target != null ? Items.IdOf(PeakWorld.PickedAs(work.Target)) : "an item";
            work.Clear();
            log.LogInfo($"Astra Link for PEAK: her errand for {what} ended: {reason}");
            if (tell) link.Event("work_ended", new LinkData().Set("reason", reason).Set("progress", progress));
        }

        /// <summary>What she is doing for you (the results' <c>task</c> / <c>was</c>).</summary>
        string Task => work.Active ? "fetching" : orders.Current == Orders.Mode.Come ? "coming" : orders.Current == Orders.Mode.Stay ? "waiting" : "following";

        /// <summary>End what she does for you: her errand, a wait, a walk up to you; she follows as usual.
        /// Asked (the stops tool), its result says it; for any other reason (a lost permission, the session's
        /// end) her errand's end is a <c>work_ended</c>.</summary>
        LinkResult StopWork(string why)
        {
            string task = Task;
            if (work.Active) EndWork("stopped", tell: why != "asked");
            if (orders.Current != Orders.Mode.Follow) orders.Follow();
            if (task != "following") log.LogInfo($"Astra Link for PEAK: she stopped {task} ({why})");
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
            // Work never outlives its permission: another player in the run, your death, the mountain left.
            if (work.Active && (state != State.Alive || !PeakWorld.Alone)) EndWork("stopped");
            if (state != State.Alive) return;
            try
            {
                WorkFrame();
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
            work.Clear();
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
