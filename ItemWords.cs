using System.Collections.Generic;

namespace AstraPeak
{
    /// <summary>
    /// The words her AI is told and may name PEAK's items by (the tools' enums): written by
    /// <c>tools/make-items.py</c> from <c>tools/told-items.txt</c>, never by hand. A berry's colour is dropped
    /// (<see cref="Colours"/>); an item whose word is not here is told as <c>other</c>.
    /// </summary>
    static class ItemWords
    {
        public static readonly HashSet<string> Told = new HashSet<string>
        {
            "crispberry",
            "berrynana",
            "clusterberry",
            "kingberry",
            "winterberry",
            "prickleberry",
            "shroomberry",
            "napberry",
            "scorchberry",
            "airline_food",
            "granola_bar",
            "trail_mix",
            "energy_drink",
            "sports_drink",
            "scout_cookies",
            "marshmallow",
            "honeycomb",
            "coconut",
            "coconut_half",
            "big_lollipop",
            "hot_dog",
            "fortified_milk",
            "egg",
            "button_shroom",
            "bugle_shroom",
            "chubby_shroom",
            "cluster_shroom",
            "weird_shroom",
            "shelf_fungus",
            "bounce_fungus",
            "cloud_fungus",
            "remedy_fungus",
            "bandages",
            "first_aid_kit",
            "antidote",
            "cure_all",
            "heat_pack",
            "sunscreen",
            "aloe_vera",
            "medicinal_root",
            "rope_spool",
            "anti_rope_spool",
            "rope_cannon",
            "chain_launcher",
            "piton",
            "climbing_chalk",
            "rescue_claw",
            "backpack",
            "balloon_bunch",
            "parasol",
            "lantern",
            "torch",
            "flare",
            "compass",
            "binoculars",
            "bugle",
            "portable_stove",
            "magic_bean",
            "dynamite",
            "passport",
            "bing_bong",
            "stick",
        };

        /// <summary>A word that starts with one of these before a told word is told without it.</summary>
        public static readonly string[] Colours = { "black", "blue", "brown", "gold", "green", "orange", "pink", "purple", "red", "yellow" };
    }
}
