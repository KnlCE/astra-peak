using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AstraPeak
{
    /// <summary>
    /// The run and its things, read from PEAK by name: whether you are alone in it (what her AI may change
    /// in the game, it may change only then), whether this is the airport, and PEAK's items — the item
    /// database (<c>ItemDatabase</c>), the items lying on the mountain (<c>Item.ALL_ITEMS</c>), their ids,
    /// names and data.
    /// </summary>
    static class PeakWorld
    {
        static readonly GameType PhotonNetworkType = GameType.Find("PhotonNetwork", "PhotonUnityNetworking");
        static readonly GameType GameUtilsType = GameType.Find("GameUtils");
        static readonly GameType ItemType = GameType.Find("Item");
        static readonly GameType ItemDatabaseType = GameType.Find("ItemDatabase");
        static readonly GameType ItemUIDataType = GameType.Find("ItemUIData");
        static readonly GameType BackpackType = GameType.Find("Backpack");
        static readonly GameType ItemInstanceDataType = GameType.Find("ItemInstanceData");

        static readonly Member<ushort> ItemId = ItemType.Member<ushort>("itemID");
        static readonly Member<object> ItemData = ItemType.Member<object>("data");
        static readonly Member<object> ItemUi = ItemType.Member<object>("UIData");
        static readonly Member<object> ItemState = ItemType.Member<object>("itemState");
        static readonly Member<Component> SecretlyOther = ItemType.Member<Component>("isSecretlyOtherItemPrefab");
        static readonly Member<string> UiName = ItemUIDataType.Member<string>("itemName");
        static readonly Member<GameObject> GroundMesh = BackpackType.Member<GameObject>("groundMesh");
        static readonly Member<GameObject> HeldMesh = BackpackType.Member<GameObject>("heldMesh");

        static readonly MethodInfo TryGetItemM = ItemType.ClrType == null ? null
            : Peak.Method(ItemDatabaseType, "TryGetItem", true, typeof(ushort), ItemType.ClrType.MakeByRefType());
        static readonly MethodInfo DestroyGoM = Peak.Method(PhotonNetworkType, "Destroy", true, typeof(GameObject));
        static readonly MethodInfo InstantiateItemRoomM = Peak.Method(PhotonNetworkType, "InstantiateItemRoom", true,
            typeof(string), typeof(Vector3), typeof(Quaternion), typeof(bool));
        static readonly MethodInfo SetItemDataM = ItemInstanceDataType.ClrType == null ? null
            : Peak.Method(ItemType, "SetItemInstanceDataRPC", false, ItemInstanceDataType.ClrType);

        /// <summary>
        /// You are alone in this run: your game hosts it (offline, or a room you made) and nobody else is
        /// in it (Photon's own player list). False in someone else's room, with anyone else in yours, and
        /// whenever it cannot be told. The meaning every Astra game integration gives "alone": the game is
        /// the host of the world and no other player is in it.
        /// </summary>
        public static bool Alone
        {
            get
            {
                if (!PhotonNetworkType.Exists) return false;
                if (PhotonNetworkType.Static<bool>("OfflineMode")) return true;
                if (!PhotonNetworkType.Static<bool>("InRoom") || !PhotonNetworkType.Static<bool>("IsMasterClient")) return false;
                var players = PhotonNetworkType.Static<Array>("PlayerList");
                return players != null && players.Length == 1;
            }
        }

        /// <summary>For the probe: the four facts <see cref="Alone"/> is made of.</summary>
        public static string AloneFacts =>
            $"offline={PhotonNetworkType.Static<bool>("OfflineMode")} inRoom={PhotonNetworkType.Static<bool>("InRoom")} " +
            $"master={PhotonNetworkType.Static<bool>("IsMasterClient")} players={PhotonNetworkType.Static<Array>("PlayerList")?.Length ?? -1}";

        /// <summary>The airport (the lobby before a run), not the mountain.</summary>
        public static bool InAirport
        {
            get
            {
                var airport = GameUtilsType.Static<string>("AIRPORT_SCENE_NAME") ?? "Airport";
                return string.Equals(SceneManager.GetActiveScene().name, airport, StringComparison.Ordinal);
            }
        }

        static readonly GameType GuiManagerType = GameType.Find("GUIManager");
        static readonly GameType LoadingType = GameType.Find("LoadingScreenHandler");

        /// <summary>PEAK's pause menu is open.</summary>
        public static bool Paused => GuiManagerType.Static<bool>("InPauseMenu");

        /// <summary>A loading screen is up.</summary>
        public static bool Loading => LoadingType.Static<bool>("loading");

        /// <summary>PEAK's item of this id from its database (the prefab), or null.</summary>
        public static Component Prefab(ushort id)
        {
            if (TryGetItemM == null) return null;
            var args = new object[] { id, null };
            try
            {
                return TryGetItemM.Invoke(null, args) is true ? args[1] as Component : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Every item in PEAK's database: id → prefab.</summary>
        public static IEnumerable<KeyValuePair<ushort, Component>> Database()
        {
            for (int id = 0; id <= 1024; id++)
            {
                var prefab = Prefab((ushort)id);
                if (prefab != null) yield return new KeyValuePair<ushort, Component>((ushort)id, prefab);
            }
        }

        /// <summary>An item's id (a prefab's or a live one's).</summary>
        public static ushort IdOf(Component item) => ItemId.Get(item);

        /// <summary>An item's data (<c>ItemInstanceData</c>: what is left of food, a rope's length, what is in a
        /// backpack), or null.</summary>
        public static object DataOf(Component item) => ItemData.Get(item);

        /// <summary>The name PEAK shows for an item ("Rope Spool").</summary>
        public static string NameOf(Component item) => UiName.Get(ItemUi.Get(item)) ?? item?.gameObject.name;

        /// <summary>The item a live item really is when picked up (PEAK swaps a few), else itself.</summary>
        public static Component PickedAs(Component item) => SecretlyOther.Get(item) ?? item;

        /// <summary>A backpack's two looks: on the ground, and carried (held or worn).</summary>
        public static bool BackpackMeshes(Component item, out GameObject ground, out GameObject carried)
        {
            ground = GroundMesh.Get(item);
            carried = HeldMesh.Get(item);
            return ground != null || carried != null;
        }

        public static bool IsBackpack(Component item) => item != null && BackpackType.Exists && BackpackType.ClrType.IsInstanceOfType(item);

        /// <summary>The items lying on the mountain now (<c>ItemState.Ground</c>), active, within
        /// <paramref name="radius"/> metres of <paramref name="from"/>.</summary>
        public static List<Component> GroundItems(Vector3 from, float radius)
        {
            var found = new List<Component>();
            if (!(ItemType.Static<IList>("ALL_ITEMS") is IList all)) return found;
            float r2 = radius * radius;
            foreach (var o in all)
            {
                if (!(o is Component item) || item == null || !item.gameObject.activeInHierarchy) continue;
                if (StateOf(item) != 0) continue; // 0 = Ground
                if ((item.transform.position - from).sqrMagnitude > r2) continue;
                found.Add(item);
            }
            return found;
        }

        /// <summary>An item's state: 0 on the ground, 1 held, 2 in a backpack; -1 unknown.</summary>
        public static int StateOf(Component item)
        {
            var s = ItemState.Get(item);
            try { return s == null ? -1 : Convert.ToInt32(s); }
            catch { return -1; }
        }

        /// <summary>Take a live item out of the run through the network (as PEAK does when you pick one up).
        /// Only the room's host may; in a run you are alone in, that is you.</summary>
        public static bool DestroyNetworked(GameObject item) => Peak.Run(DestroyGoM, null, item);

        /// <summary>Put an item of <paramref name="id"/> on the ground at <paramref name="at"/>, with its data,
        /// through the network the way PEAK drops one: <c>PhotonNetwork.InstantiateItemRoom</c> of the prefab's
        /// bare name (it adds PEAK's item folder itself), then its data. Only the room's host may; alone, that is
        /// you. False when nothing was put down.</summary>
        public static bool Drop(ushort id, object data, Vector3 at)
        {
            var prefab = Prefab(id);
            if (prefab == null || InstantiateItemRoomM == null || ItemType.ClrType == null) return false;
            var placed = Peak.Call<GameObject>(InstantiateItemRoomM, null, null, prefab.gameObject.name, at, Quaternion.identity, true);
            if (placed == null) return false;
            var item = placed.GetComponent(ItemType.ClrType);
            if (item != null && data != null && !Peak.Run(SetItemDataM, item, data))
                Peak.Log?.Invoke($"{prefab.gameObject.name} put down without its data");
            return true;
        }
    }
}
