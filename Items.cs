using System.Text;
using UnityEngine;

namespace AstraPeak
{
    /// <summary>
    /// PEAK's items under the words her AI uses: an item's word is the name PEAK SHOWS for it, in snake case
    /// ("Piton" → <c>piton</c>, "Pandora's Lunchbox" → <c>pandoras_lunchbox</c>) — what the player sees and
    /// says, never a prefab's name. PEAK shows a poisonous mushroom under the harmless one's name; so does
    /// she, and she never tells the player what the game keeps from them. What her AI is told and may name is
    /// the 62 commonest (<see cref="ItemWords"/>, <c>tools/make-items.py</c>: the AI is told no enum longer
    /// than 64), a berry without its colour ("green_crispberry" → <c>crispberry</c>); any other item is told
    /// as <c>other</c>. A word names every item told by it.
    /// </summary>
    static class Items
    {
        /// <summary>What an item not in <see cref="ItemWords"/> is told as.</summary>
        public const string Other = "other";

        /// <summary>The word of an item (a prefab or a live one), or null.</summary>
        public static string IdOf(Component item) => item == null ? null : Snake(PeakWorld.NameOf(item));

        /// <summary>The word of the item of this number, or null.</summary>
        public static string IdOf(ushort number) => IdOf(PeakWorld.Prefab(number));

        /// <summary>The word her AI is told: the item's own when it is told, without a berry's colour, else
        /// <see cref="Other"/>.</summary>
        public static string Word(Component item)
        {
            var id = IdOf(item);
            if (id == null) return Other;
            if (ItemWords.Told.Contains(id)) return id;
            int cut = id.IndexOf('_');
            if (cut > 0 && System.Array.IndexOf(ItemWords.Colours, id.Substring(0, cut)) >= 0 && ItemWords.Told.Contains(id.Substring(cut + 1)))
                return id.Substring(cut + 1);
            return Other;
        }

        /// <summary>The word of the item of this number, as her AI is told it.</summary>
        public static string Word(ushort number) => Word(PeakWorld.Prefab(number));

        /// <summary>Whether <paramref name="item"/> is what her AI named (<paramref name="word"/>, a told word; null
        /// names anything).</summary>
        public static bool Is(Component item, string word) => item != null && (word == null || Word(item) == word);

        /// <summary>"Rope Spool" → "rope_spool", "Pandora's Lunchbox" → "pandoras_lunchbox": the clone suffix and
        /// apostrophes dropped, anything else but letters and digits a separator, words split where the case
        /// goes from lower (or a digit) to upper. <c>tools/make-items.py</c> has the same rule.</summary>
        public static string Snake(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int cut = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (cut > 0) name = name.Substring(0, cut);
            if (name.EndsWith("(Clone)", System.StringComparison.Ordinal)) name = name.Substring(0, name.Length - 7);
            var sb = new StringBuilder(name.Length + 8);
            char prev = '\0';
            foreach (char ch in name)
            {
                if (ch == '\'' || ch == '’') continue;
                if (char.IsLetterOrDigit(ch))
                {
                    bool boundary = char.IsUpper(ch) && sb.Length > 0 && (char.IsLower(prev) || char.IsDigit(prev));
                    if (boundary && sb[sb.Length - 1] != '_') sb.Append('_');
                    sb.Append(char.ToLowerInvariant(ch));
                }
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_')
                {
                    sb.Append('_');
                }
                prev = ch;
            }
            while (sb.Length > 0 && sb[sb.Length - 1] == '_') sb.Length--;
            return sb.Length == 0 ? null : sb.ToString();
        }
    }
}
