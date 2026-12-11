using System;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;

namespace AstraPeak
{
    /// <summary>
    /// How this plugin reaches PEAK's code: by NAME, at run time (<see cref="GameType"/> for fields and
    /// properties, <see cref="Method"/> and <see cref="Call{T}"/> for methods), never by compiling against
    /// the game's assemblies, so a machine without the game builds it (the same helpers as Astra for
    /// Valheim's <c>Valheim.cs</c>). Every name is checked against the installed game with
    /// <c>tools/check-game-members</c> in astra-bepinex.
    /// </summary>
    static class Peak
    {
        /// <summary>
        /// Load the assemblies PEAK's types live in before the first <see cref="GameType.Find"/>: a type not
        /// found is cached as missing for good. Loading one the game loads anyway changes nothing.
        /// </summary>
        public static void LoadAssemblies()
        {
            foreach (var name in new[] { "Assembly-CSharp", "PhotonUnityNetworking", "PhotonRealtime", "Zorro.Core.Runtime" })
            {
                try { Assembly.Load(name); }
                catch { /* not this game, or renamed: every lookup then reads as its default */ }
            }
        }

        static readonly List<string> missing = new List<string>();

        /// <summary>Every method lookup that missed, once each (the methods' half of
        /// <see cref="GameType.Missing"/>).</summary>
        public static IReadOnlyList<string> MissingMethods
        {
            get { lock (missing) return missing.ToArray(); }
        }

        internal static void Missed(string what)
        {
            lock (missing)
            {
                if (!missing.Contains(what)) missing.Add(what);
            }
        }

        /// <summary>A method with exactly these parameter types, public or not, or null (recorded in
        /// <see cref="MissingMethods"/>).</summary>
        public static MethodInfo Method(Type type, string name, bool isStatic, params Type[] parameters)
        {
            MethodInfo m = null;
            try
            {
                var flags = (isStatic ? BindingFlags.Static : BindingFlags.Instance) | BindingFlags.Public | BindingFlags.NonPublic;
                m = type?.GetMethod(name, flags, null, parameters, null);
            }
            catch
            {
                m = null;
            }
            if (m == null) Missed("method " + (type?.Name ?? "<missing type>") + "." + name);
            return m;
        }

        public static MethodInfo Method(GameType type, string name, bool isStatic, params Type[] parameters) =>
            Method(type.ClrType, name, isStatic, parameters);

        /// <summary>Call a method found by <see cref="Method(Type, string, bool, Type[])"/>; null, a throw or
        /// a wrong result type: <paramref name="fallback"/>.</summary>
        public static T Call<T>(MethodInfo method, object instance, T fallback, params object[] args)
        {
            if (method == null || (!method.IsStatic && instance == null)) return fallback;
            try
            {
                var r = method.Invoke(instance, args);
                return r is T v ? v : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>Call a method that returns nothing; false when it is missing or threw.</summary>
        public static bool Run(MethodInfo method, object instance, params object[] args)
        {
            if (method == null || (!method.IsStatic && instance == null)) return false;
            try
            {
                method.Invoke(instance, args);
                return true;
            }
            catch (Exception e)
            {
                Log?.Invoke($"{method.DeclaringType?.Name}.{method.Name} threw: {(e.InnerException ?? e).Message}");
                return false;
            }
        }

        /// <summary>Where a failed call is said (the plugin's log).</summary>
        internal static Action<string> Log;
    }

    /// <summary>
    /// <c>Zorro.Core.Optionable&lt;byte&gt;</c>, PEAK's "a slot, or none". Its own class, so its lookups run at
    /// its first use, after <see cref="Peak.LoadAssemblies"/>, never at the plugin's first touch of
    /// <see cref="Peak"/>.
    /// </summary>
    static class Slot
    {
        static readonly Type OptionableByte = MakeOptionableByte();
        static readonly MethodInfo SomeM = Peak.Method(OptionableByte, "Some", true, typeof(byte));
        static readonly MethodInfo NoneM = OptionableByte?.GetProperty("None", BindingFlags.Static | BindingFlags.Public)?.GetGetMethod();
        static readonly PropertyInfo IsSomeP = OptionableByte?.GetProperty("IsSome");
        static readonly PropertyInfo ValueP = OptionableByte?.GetProperty("Value");

        static Type MakeOptionableByte()
        {
            var open = GameType.Find("Optionable`1", "Zorro.Core.Runtime").ClrType;
            try { return open?.MakeGenericType(typeof(byte)); }
            catch { return null; }
        }

        /// <summary><c>Optionable&lt;byte&gt;.Some(slot)</c>, or null when the type is missing.</summary>
        public static object Some(byte slot) => Peak.Call<object>(SomeM, null, null, slot);

        /// <summary><c>Optionable&lt;byte&gt;.None</c>, or null when the type is missing.</summary>
        public static object None() => Peak.Call<object>(NoneM, null, null);

        /// <summary>The slot an <c>Optionable&lt;byte&gt;</c> holds, or -1 for none (or not one).</summary>
        public static int Of(object optionable)
        {
            if (optionable == null || IsSomeP == null || ValueP == null) return -1;
            try
            {
                return (bool)IsSomeP.GetValue(optionable) ? (byte)ValueP.GetValue(optionable) : -1;
            }
            catch
            {
                return -1;
            }
        }
    }
}
