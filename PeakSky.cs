using Astra.Sdk;
using BepInEx.Configuration;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// Her ambient in PEAK. PEAK darkens its mountain at night with sky colours of its own. Its day-night
    /// cycle (<c>DayNightManager</c>) sets the shader globals <c>SkyTopColor</c>, <c>SkyMidColor</c> and
    /// <c>SkyBottomColor</c> from its profile for the hour and the biome, and its rock, fog and water shaders
    /// read them. The scene's ambient (<c>RenderSettings.ambientLight</c>, which its <c>AmbienceManager</c> sets
    /// every frame) stays as bright at night as by day. Read from the scene, she was lit at night as by day.
    /// <para>
    /// So this hands the foundation her ambient (<see cref="GameIntegration.UseAmbient"/>) as a Trilight: the
    /// scene's colour, dimmed from above, around and below by how much darker PEAK's top, middle and bottom sky
    /// colour is now than at noon in the same biome (never brighter than the scene), times
    /// <c>[Light] SkyAmbient</c>. At noon she is lit exactly as before; at night as much darker as PEAK's own
    /// sky is. The day sky's own hue (a cyan the rock shaders tint by) is not put on her: the scouts are not
    /// tinted by it either. Where there is no day-night cycle (the airport, the menus) she keeps the scene's.
    /// </para>
    /// </summary>
    sealed class PeakSky
    {
        static readonly GameType DayNightType = GameType.Find("DayNightManager");
        static readonly GameType ProfileType = GameType.Find("DayNightProfile");
        static readonly Member<object> CurrentProfile = DayNightType.Member<object>("currentProfile");
        static readonly Member<object> NewProfile = DayNightType.Member<object>("newProfile");
        static readonly Member<float> ProfileBlend = DayNightType.Member<float>("profileBlend");
        static readonly Member<Gradient> TopGradient = ProfileType.Member<Gradient>("skyTopGradient");
        static readonly Member<Gradient> MidGradient = ProfileType.Member<Gradient>("skyMidGradient");
        static readonly Member<Gradient> BottomGradient = ProfileType.Member<Gradient>("skyBottomGradient");
        static readonly int Top = Shader.PropertyToID("SkyTopColor");
        static readonly int Mid = Shader.PropertyToID("SkyMidColor");
        static readonly int Bottom = Shader.PropertyToID("SkyBottomColor");

        /// <summary>
        /// By the meter on the beach at midnight, one frame, only this changed: her white jacket was 3.2 times as bright
        /// as the sand beside her with the scene's ambient, 1.4 times with PEAK's sky followed in full (1, 1). At dusk it
        /// matched a cream suitcase beside her (0.37 against 0.39); by day her ambient is the scene's to the third
        /// digit. At night the moon and PEAK's own lamp by the scout light her more than the ambient left, so a
        /// smaller gain or a steeper curve would hardly darken her further.
        /// </summary>
        const float DefaultGain = 1f, DefaultCurve = 1f;

        readonly ConfigEntry<float> gain, curve;

        public PeakSky(GameIntegration astra, ConfigFile config)
        {
            gain = config.Bind("Light", "SkyAmbient", DefaultGain,
                "Her ambient on the mountain: the scene's, dimmed by how much darker PEAK's own sky is now than at noon, times this. " +
                "0: the scene's ambient as it is, as bright at night as by day.");
            curve = config.Bind("Light", "SkyCurve", DefaultCurve,
                "How closely her ambient follows the sky's dimming: 1 in full proportion, 0.5 as its square root (a night less dark on her).");
            astra.UseAmbient(Read);
        }

        /// <summary>PEAK's day-night cycle is running (on the mountain, not in the airport).</summary>
        public static bool Cycle => Instance != null;

        static object Instance => DayNightType.Static<Object>("instance") is Object o && o != null ? o : null;

        /// <summary>The three sky colours as PEAK set them this frame (as <c>Shader.SetGlobalColor</c> was given them).</summary>
        public static Color TopColour => Shader.GetGlobalColor(Top);
        public static Color MidColour => Shader.GetGlobalColor(Mid);
        public static Color BottomColour => Shader.GetGlobalColor(Bottom);

        /// <summary>How bright each sky colour is now against noon in the same biome (top, middle, bottom):
        /// 1 at noon, PEAK's own night below it; null when PEAK's profile cannot be read.</summary>
        public static Vector3? Dimming()
        {
            var dn = Instance;
            if (dn == null) return null;
            object cur = CurrentProfile.Get(dn), next = NewProfile.Get(dn);
            if (cur == null) return null;
            if (next == null) next = cur;
            float blend = ProfileBlend.Get(dn);
            float? Band(Member<Gradient> g, Color now)
            {
                Gradient a = g.Get(cur), b = g.Get(next);
                if (a == null || b == null) return null;
                float noon = Luma(Color.Lerp(a.Evaluate(0.5f), b.Evaluate(0.5f), blend));
                return noon > 1e-4f ? Mathf.Clamp01(Luma(now) / noon) : (float?)null;
            }
            float? t = Band(TopGradient, TopColour), m = Band(MidGradient, MidColour), d = Band(BottomGradient, BottomColour);
            if (!t.HasValue || !m.HasValue || !d.HasValue) return null;
            return new Vector3(t.Value, m.Value, d.Value);
        }

        /// <summary>The luminance of a colour given in gamma, once linear.</summary>
        static float Luma(Color gamma)
        {
            var c = gamma.linear;
            return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        }

        AmbientLight? Read()
        {
            float k = gain.Value, p = Mathf.Clamp(curve.Value, 0f, 4f);
            if (!(k > 0) || !(Dimming() is Vector3 dim)) return null;
            var scene = RenderSettings.ambientLight.linear;
            scene.a = 1;
            Color Lit(float f)
            {
                var c = scene * (Mathf.Pow(f, p) * k);
                c.a = 1;
                return c;
            }
            return new AmbientLight(Lit(dim.x), Lit(dim.y), Lit(dim.z));
        }
    }
}
