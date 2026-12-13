using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// YOUR scout's pockets, read and changed the way PEAK itself does it:
    /// <list type="bullet">
    /// <item>an item leaves a slot like eaten food does (<c>Item.Consume</c>): <c>Player.EmptySlot(slot)</c>,
    /// then, if it was in your hands, <c>CharacterItems.EquipSlot(slot)</c> of the now empty slot, which
    /// takes the held item out of the run;</item>
    /// <item>an item arrives like a picked-up one (<c>Item.RequestPickup</c> → <c>OnPickupAccepted</c>):
    /// <c>Player.AddItem(id, data)</c> into the first free slot (a backpack onto your back), then
    /// <c>EquipSlot</c> of that slot unless you are climbing.</item>
    /// </list>
    /// Its data travels with it (<c>ItemInstanceData</c>: bites left, a rope's length, a backpack's
    /// contents). PEAK lets only the room's host change a player's pockets this way; in a run you are
    /// alone in, that is you — every caller checks <see cref="PeakWorld.Alone"/> first.
    /// </summary>
    static class Inventory
    {
        /// <summary>PEAK's slot numbers: 0–2 your pockets, 3 your back.</summary>
        public const byte BackSlot = 3;

        static readonly GameType PlayerType = GameType.Find("Player");
        static readonly GameType CharacterType = GameType.Find("Character");
        static readonly GameType CharacterRefsType = GameType.Find("CharacterRefs");
        static readonly GameType CharacterItemsType = GameType.Find("CharacterItems");
        static readonly GameType CharacterDataType = GameType.Find("CharacterData");
        static readonly GameType ItemSlotType = GameType.Find("ItemSlot");
        static readonly GameType ItemInstanceDataType = GameType.Find("ItemInstanceData");

        static readonly Member<object> Refs = CharacterType.Member<object>("refs");
        static readonly Member<object> Data = CharacterType.Member<object>("data");
        static readonly Member<object> Items = CharacterRefsType.Member<object>("items");
        static readonly Member<object> SelectedSlot = CharacterItemsType.Member<object>("currentSelectedSlot");
        static readonly Member<Component> CurrentItem = CharacterDataType.Member<Component>("currentItem");
        static readonly Member<bool> ClimbingAnything = CharacterDataType.Member<bool>("isClimbingAnything");
        static readonly Member<Component> SlotPrefab = ItemSlotType.Member<Component>("prefab");
        static readonly Member<object> SlotData = ItemSlotType.Member<object>("data");
        static readonly Member<byte> SlotId = ItemSlotType.Member<byte>("itemSlotID");

        static readonly MethodInfo GetItemSlotM = Peak.Method(PlayerType, "GetItemSlot", false, typeof(byte));
        static readonly MethodInfo AddItemM = ItemSlotType.ClrType == null || ItemInstanceDataType.ClrType == null ? null
            : Peak.Method(PlayerType, "AddItem", false, typeof(ushort), ItemInstanceDataType.ClrType, ItemSlotType.ClrType.MakeByRefType());
        static readonly MethodInfo RefreshWeightM = Peak.Method(CharacterItemsType, "RefreshAllCharacterCarryWeight", false);
        static MethodInfo emptySlotM, equipSlotM;

        static object LocalPlayer => PlayerType.Static<object>("localPlayer");
        static object LocalCharacter => CharacterType.Static<object>("localCharacter");
        static object CharacterItems => Items.Get(Refs.Get(LocalCharacter));

        /// <summary>The slot whose item is in your hands, or -1.</summary>
        public static int Selected => Slot.Of(SelectedSlot.Get(CharacterItems));

        /// <summary>What is in slot <paramref name="slot"/> (0–2, or <see cref="BackSlot"/>): its prefab and
        /// its data; false when empty or unknown.</summary>
        public static bool Peek(byte slot, out Component prefab, out object data)
        {
            var s = Peak.Call<object>(GetItemSlotM, LocalPlayer, null, slot);
            prefab = SlotPrefab.Get(s);
            data = SlotData.Get(s);
            return prefab != null;
        }

        /// <summary>
        /// Take what is in <paramref name="slot"/> out of your pockets (or off your back), with its data, the
        /// way PEAK takes eaten food out: the item in your hands, if it was that one, leaves the run. False,
        /// and nothing changed, when the slot is empty or PEAK's methods are not there.
        /// </summary>
        public static bool Take(byte slot, out ushort id, out object data)
        {
            id = 0;
            data = null;
            var player = LocalPlayer;
            var items = CharacterItems;
            if (player == null || items == null || !Peek(slot, out var prefab, out data)) return false;
            if (!ResolveSlotMethods(player, items)) return false;
            id = PeakWorld.IdOf(prefab);
            bool inHands = Selected == slot && CurrentItem.Get(Data.Get(LocalCharacter)) != null;
            if (!Peak.Run(emptySlotM, player, Slot.Some(slot), true)) return false;
            // Only what really left your pockets goes into her bag: an EmptySlot that ran and changed nothing
            // would make it a copy.
            if (Peek(slot, out _, out _)) return false;
            if (inHands) Peak.Run(equipSlotM, items, Slot.Some(slot));
            Peak.Run(RefreshWeightM, items);
            return true;
        }

        /// <summary>
        /// Put an item into your pockets (a backpack onto your back), with its data, the way PEAK puts a
        /// picked-up one there; into your hands when <paramref name="toHands"/> and you are not climbing.
        /// The slot it went to; <see cref="SomeSlot"/> when PEAK took it but its slot could not be read (it is
        /// yours all the same: never give it again); -1 when there was no room (nothing changed).
        /// </summary>
        public static int Give(ushort id, object data, bool toHands)
        {
            var player = LocalPlayer;
            var items = CharacterItems;
            if (player == null || items == null || AddItemM == null || !ResolveSlotMethods(player, items)) return -1;
            var args = new object[] { id, data, null };
            try
            {
                if (!(AddItemM.Invoke(player, args) is true)) return -1;
            }
            catch (System.Exception e)
            {
                Peak.Log?.Invoke("Player.AddItem threw: " + (e.InnerException ?? e).Message);
                return -1;
            }
            int slot = SlotId.Get(args[2], 255);
            bool climbing = ClimbingAnything.Get(Data.Get(LocalCharacter));
            if (toHands && !climbing && slot != BackSlot && slot != 255) Peak.Run(equipSlotM, items, Slot.Some((byte)slot));
            Peak.Run(RefreshWeightM, items);
            return slot;
        }

        /// <summary><see cref="Give"/>'s answer for an item PEAK took into a slot it did not say.</summary>
        public const int SomeSlot = 255;

        /// <summary>A free pocket for an item of this id (a backpack: your back is free).</summary>
        public static bool HasRoomFor(Component prefab)
        {
            if (PeakWorld.IsBackpack(prefab)) return !Peek(BackSlot, out _, out _);
            for (byte s = 0; s < 3; s++)
                if (!Peek(s, out _, out _)) return true;
            return false;
        }

        // EmptySlot(Optionable<byte>, bool) and EquipSlot(Optionable<byte>): found once the Optionable type
        // is known (it is generic, so it is taken from the method's own parameter).
        static bool ResolveSlotMethods(object player, object items)
        {
            if (emptySlotM == null) emptySlotM = ByName(player.GetType(), "EmptySlot", 2);
            if (equipSlotM == null) equipSlotM = ByName(items.GetType(), "EquipSlot", 1);
            return emptySlotM != null && equipSlotM != null;
        }

        static MethodInfo ByName(System.Type type, string name, int parameters)
        {
            foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == name && m.GetParameters().Length == parameters) return m;
            Peak.Missed("method " + type.Name + "." + name);
            return null;
        }
    }
}
