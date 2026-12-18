using Astra.Bridge;
using Astra.Sdk;
using BepInEx;

namespace AstraPeak
{
    /// <summary>
    /// Astra for PEAK. The Astra foundation already makes her work here; this plugin makes her a
    /// climbing companion:
    /// <list type="bullet">
    /// <item>she accompanies YOUR scout (<c>Character.localCharacter</c>), never another player's;</item>
    /// <item>she is about as tall as your scout (sized to it, not a fixed scale);</item>
    /// <item>she walks the mountain on its terrain, waits at the foot of a wall while you climb, and
    /// LEAPS up to you once you stand on top, instead of appearing out of nowhere
    /// (<see cref="MountainBrain"/>);</item>
    /// <item>she tells her animation set the raw fact <c>climbing</c>; an animation pack decides what
    /// that looks like;</item>
    /// <item>while you climb, PEAK's own climbing animation can be captured for her — only if you
    /// switched capture on for PEAK in Astra (off by default); Astra then asks you whether to use it
    /// for <c>climbing</c>. A captured clip never leaves your machine.</item>
    /// </list>
    /// </summary>
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        void Awake()
        {
            Peak.LoadAssemblies();
            Peak.Log = Logger.LogWarning;
            var astra = AstraSdk.Register(MyPluginInfo.PLUGIN_GUID, "PEAK")
                .DeclareParam("climbing", ParamType.Bool)
                .DeclareParam("climb_speed", ParamType.Float);
            // What she visibly holds and wears; it names her bones (rightHand, chest) here, as the hello says
            // them when the game connects.
            looks = new HerLooks(astra, Config, Logger);
            // About as tall as your scout, measured (PeakPlayer reports its standing height). A fixed
            // Scale = 2 (2026-10-06, "PEAK's world is built bigger") made her twice the scout's
            // height, seen in the game. The player's own Astra.Scale in the config still wins;
            // until the scout has stood for a second she is her own size.
            astra.Defaults.MatchPlayerHeight = 0.95f;
            // PEAK's walkable world: its terrain, its map pieces and props; never the scouts or ropes.
            astra.Defaults.GroundLayers = "Terrain,Map,Default";
            // A mountain is tall: she leaps after you rather than appear, so let her be far first.
            astra.Defaults.TeleportDistance = 60f;
            astra.Defaults.FollowStart = 4f;
            astra.UsePlayer(_ => PeakPlayer.Locate());
            // Her ambient on the mountain is PEAK's own sky, dark at night as the rock is (PeakSky).
            sky = new PeakSky(astra, Config);
            brain = new MountainBrain(orders, work, trails, Config, Logger.LogInfo);
            astra.UseBrain(brain);
            // Her own climb (MountainBrain on your trail): climbing while she is on the rock, and how fast.
            astra.OnFrame(f =>
            {
                f.Params.Set("climbing", brain.Climbing);
                f.Params.Set("climb_speed", brain.ClimbSpeed);
            });
            // The scout's own climb, as her move for `climbing`: recorded while she climbs your trail (a couple
            // of metres behind you, so your scout climbs too for nearly all of it), and only while the player has
            // capture switched on for PEAK in Astra. The scouts are a Generic rig, so the bones are
            // named; AimJoint turns the upper body with where the player looks, so it is held still.
            astra.CaptureWhile("climbing", "climb", () => PeakPlayer.Animator, PeakPlayer.Bones, still: PeakPlayer.Still);
            // The measurement before her items and her climbing (docs/PROBE.md): off unless switched on. It
            // runs in this plugin's own Update, so it reads the run even while she is not drawn.
            // Astra Link: what her AI may do here and what it is told (astra-gi.toml [integration.link]).
            // Nothing runs unless Astra started PEAK with Link on for it.
            link = new PeakLink(astra, orders, bag, work, looks, () => brain.Climbing, Logger);
            probe = new Probe(astra, looks, Config, Logger);
            brain.Diagnose = () => probe.On;
            Logger.LogInfo("Astra will climb PEAK with you");
        }

        readonly Orders orders = new Orders();
        readonly HerBag bag = new HerBag();
        readonly HerWork work = new HerWork();
        readonly ClimbTrail trails = new ClimbTrail();
        MountainBrain brain;
        PeakSky sky;
        object scout;
        HerLooks looks;
        PeakLink link;
        Probe probe;

        void Update()
        {
            var now = PeakPlayer.LocalCharacter;
            // A new scout (a new run): your old climbs are another mountain's. A frame with no scout at all is not
            // one: it dropped her climb halfway up a wall (2026-12-13).
            if (now != null && !ReferenceEquals(now, scout))
            {
                if (scout != null) trails.Clear();
                scout = now;
            }
            if (now != null && bag.Check(now)) work.Clear(); // a new run: her bag and her errand are the old one's
            link?.Frame();
            if (now != null) trails.Frame();
            looks?.Sync(bag);
            looks?.Frame();
            probe?.Frame();
        }

        void OnApplicationQuit() => link?.Quit();

        void FixedUpdate() => probe?.FixedFrame();
    }
}
