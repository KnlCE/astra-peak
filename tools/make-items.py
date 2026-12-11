#!/usr/bin/env python3
"""Write ItemWords.cs: the words her AI names PEAK's items by. With the probe's item list, first refresh
tools/peak-items.txt from it.

    py -I tools/make-items.py [astra.peak.items.tsv]

An item's word is its SHOWN name in snake case ("Piton" -> "piton", "Pandora's Lunchbox" ->
"pandoras_lunchbox"), the rule Items.Snake applies in the game, because:
  - it is what the player sees and says ("give me the piton"), where a prefab name is not ("ClimbingSpike");
  - PEAK gives a poisonous mushroom the same shown name as the harmless one: so does her AI, and she never
    tells the player what the game keeps from them.

tools/peak-items.txt is every word PEAK has (the probe's list, F10 with [Probe] Enabled; docs/PROBE.md),
the chess pieces of one map left out. tools/told-items.txt is the words her AI is TOLD and may NAME: at most
62, because a string the AI is told is an enum of at most 64 (link-v1.md section 6, the AI profile) and
player_items' adds "none" and "other". A berry's colour is dropped ("green_crispberry" -> "crispberry", one
of COLOURS before a told word); an item whose word is not told is "other". Every told word must be one of
PEAK's, or one of PEAK's without its colour. Then run tools/make-schemas.py.
"""
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CHESS = {"bishop", "king", "knight", "pawn", "queen", "rook"}
COLOURS = ["black", "blue", "brown", "gold", "green", "orange", "pink", "purple", "red", "yellow"]
MOST_TOLD = 62


def snake(name):
    """Items.Snake: the clone suffix and apostrophes dropped, anything else but letters and digits a
    separator, words split where the case goes from lower (or a digit) to upper."""
    if not name:
        return None
    cut = name.find(" (")
    if cut > 0:
        name = name[:cut]
    if name.endswith("(Clone)"):
        name = name[:-7]
    out = []
    prev = ""
    for ch in name:
        if ch in "'’":
            continue
        if ch.isalnum():
            if ch.isupper() and out and (prev.islower() or prev.isdigit()) and out[-1] != "_":
                out.append("_")
            out.append(ch.lower())
        elif out and out[-1] != "_":
            out.append("_")
        prev = ch
    while out and out[-1] == "_":
        out.pop()
    return "".join(out) or None


def read_words(rel):
    with open(os.path.join(ROOT, "tools", rel), encoding="utf-8") as f:
        return [w for w in f.read().split() if w]


def uncoloured(word):
    head, _, rest = word.partition("_")
    return rest if head in COLOURS and rest else word


def main():
    if len(sys.argv) > 2:
        sys.exit(__doc__)
    if len(sys.argv) == 2:
        words = set()
        with open(sys.argv[1], encoding="utf-8") as f:
            next(f)
            for line in f:
                parts = line.rstrip("\r\n").split("\t")
                w = snake(parts[2]) if len(parts) >= 3 else None
                if w and w not in CHESS:
                    words.add(w)
        with open(os.path.join(ROOT, "tools", "peak-items.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(sorted(words)) + "\n")
        print(f"make-items: {len(words)} words of PEAK's into tools/peak-items.txt")
    peak = set(read_words("peak-items.txt"))
    told = read_words("told-items.txt")
    known = peak | {uncoloured(w) for w in peak}
    bad = [w for w in told if w not in known]
    if bad:
        sys.exit(f"make-items: told words PEAK does not have: {bad}")
    if len(told) != len(set(told)) or len(told) > MOST_TOLD or {"other", "none"} & set(told):
        sys.exit(f"make-items: tools/told-items.txt must hold at most {MOST_TOLD} unique words, neither 'other' nor 'none'")
    lines = ",\n".join(f'            "{w}"' for w in told)
    colours = ", ".join(f'"{c}"' for c in COLOURS)
    cs = f"""using System.Collections.Generic;

namespace AstraPeak
{{
    /// <summary>
    /// The words her AI is told and may name PEAK's items by (the tools' enums): written by
    /// <c>tools/make-items.py</c> from <c>tools/told-items.txt</c>, never by hand. A berry's colour is dropped
    /// (<see cref="Colours"/>); an item whose word is not here is told as <c>other</c>.
    /// </summary>
    static class ItemWords
    {{
        public static readonly HashSet<string> Told = new HashSet<string>
        {{
{lines},
        }};

        /// <summary>A word that starts with one of these before a told word is told without it.</summary>
        public static readonly string[] Colours = {{ {colours} }};
    }}
}}
"""
    with open(os.path.join(ROOT, "ItemWords.cs"), "w", encoding="utf-8", newline="\n") as f:
        f.write(cs)
    print(f"make-items: {len(told)} told words into ItemWords.cs")


if __name__ == "__main__":
    main()
