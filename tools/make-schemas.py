#!/usr/bin/env python3
"""Write astra/context.json, astra/tools/*.json and astra/events/*.json: the schemas of Astra Link for PEAK.

    py -I tools/make-schemas.py

One place for the words her AI is told (link-v1.md section 6: facts only, every string an enum), so the
enums cannot drift from each other. tools/check-link.py checks them against the C# that says them
(PeakPlayer.Status, PeakLink's words) and against the spec's profiles.
"""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASTRA = os.path.join(ROOT, "astra")
SCHEMA = "https://json-schema.org/draft/2020-12/schema"

# PEAK's afflictions in its own order (CharacterAfflictions.STATUSTYPE), as PeakLink.Word says them.
AFFLICTIONS = ["injury", "hunger", "cold", "poison", "crab", "curse", "drowsy", "weight", "hot",
               "thorns", "spores", "web", "arrow", "petrify", "fly_trap"]
# The biomes of PEAK's mountain (Biome.BiomeType, lowercased; PeakLink.BiomeWord), and "unknown".
BIOMES = ["shore", "tropics", "roots", "alpine", "mesa", "volcano", "peak", "swamp", "temple",
          "grasslands", "ocean", "skyblock", "hell", "unknown"]
CLIMBING = ["none", "wall", "rope", "vine"]
MOVES = ["follow", "stay", "come"]
TASKS = ["following", "waiting", "coming", "fetching"]
# PEAK's items by their shown names, the 62 commonest (tools/told-items.txt, tools/make-items.py; Items.Word).
# What her AI may name is ITEMS; what it may be told is ITEMS and "other" (any item not told).
with open(os.path.join(ROOT, "tools", "told-items.txt"), encoding="utf-8") as f:
    ITEMS = [w for w in f.read().split() if w]
TOLD = ITEMS + ["other"]
PLACES = ["hands", "pocket", "back"]
# The player's slots, as player_items says which one is in their hands.
SLOTS = ["pocket_1", "pocket_2", "pocket_3", "back"]
# How her errand ended (work_ended): the spec's closed list, the words PeakLink.EndWork says.
ENDED = ["done", "bag_full", "nothing_left", "too_far", "stopped", "failed"]


def obj(props, required=(), **extra):
    d = {"$schema": SCHEMA, "type": "object", "additionalProperties": False}
    if required:
        d["required"] = list(required)
    d["properties"] = props
    d.update(extra)
    return d


def enum(values, description=None):
    d = {"type": "string", "enum": list(values)}
    if description:
        d["description"] = description
    return d


def integer(lo, hi, description=None):
    d = {"type": "integer", "minimum": lo, "maximum": hi}
    if description:
        d["description"] = description
    return d


def number(lo, hi, description=None):
    d = {"type": "number", "minimum": lo, "maximum": hi}
    if description:
        d["description"] = description
    return d


def boolean(description=None):
    d = {"type": "boolean"}
    if description:
        d["description"] = description
    return d


pct = lambda what: integer(0, 100, what)

files = {
    "context.json": obj({
        "biome": enum(BIOMES, "The biome of the mountain's part the run is in"),
        "segment": integer(0, 6, "The mountain's part: 0 the beach, then one more at every campfire, 5 the peak's"),
        "stamina_pct": pct("The player's stamina, to 10"),
        "stamina_max_pct": pct("What the player's afflictions leave of the stamina bar, to 5"),
        "worst_affliction": enum(["none"] + AFFLICTIONS, "The affliction that takes most of the bar (over 5 %)"),
        "climbing": enum(CLIMBING, "What the player holds on to"),
        "height_m": integer(-1000, 5000, "The player's height in the world, metres, to 10"),
        "her_bag": integer(0, 4, "How many things you carry for the player"),
    }, ["biome", "segment", "stamina_pct", "stamina_max_pct", "worst_affliction", "climbing", "height_m", "her_bag"]),

    "tools/move.json": obj({
        "to": enum(MOVES, "follow: climb with the player again; stay: wait where you stand; come: walk up to the player"),
    }, ["to"]),
    "tools/move.result.json": obj({
        "doing": enum(MOVES),
        "distance_m": number(0, 10000, "come: how far you were from the player"),
    }, ["doing"]),

    "tools/get_status.json": obj({}),
    "tools/get_status.result.json": obj({
        "stamina_pct": pct("Stamina, with any extra stamina"),
        "stamina_max_pct": pct("What the afflictions leave of the stamina bar"),
        "worst_affliction": enum(["none"] + AFFLICTIONS, "The affliction that takes most of the bar"),
        "worst_pct": pct("Its share of the bar"),
        "second_affliction": enum(AFFLICTIONS, "The next worst, if any"),
        "second_pct": pct("Its share of the bar"),
        "passed_out": boolean("Passed out: a friend could carry them"),
        "climbing": enum(CLIMBING),
    }, ["stamina_pct", "stamina_max_pct", "worst_affliction", "passed_out", "climbing"]),

    "tools/player_items.json": obj({}),
    "tools/player_items.result.json": obj({
        "hands": enum(["none"] + SLOTS, "Which of the player's slots is in their hands; the item is in that slot's field"),
        "pocket_1": enum(["none"] + TOLD),
        "pocket_2": enum(["none"] + TOLD),
        "pocket_3": enum(["none"] + TOLD),
        "back": enum(["none"] + TOLD, "What the player wears on their back: a backpack, with what is in it"),
    }, ["hands", "pocket_1", "pocket_2", "pocket_3", "back"]),

    "tools/bag_contents.json": obj({}),
    "tools/bag_contents.result.json": obj({
        "count": integer(0, 4, "How many things you carry for the player"),
        "free": integer(0, 4, "How many more you can carry"),
        "task": enum(TASKS, "What you are doing for the player"),
        "item_1": enum(TOLD, "The first thing in your bag"),
        "item_2": enum(TOLD),
        "item_3": enum(TOLD),
        "item_4": enum(TOLD),
    }, ["count", "free", "task"]),

    "tools/take.json": obj({
        "item": enum(ITEMS, "What to take from the player; if not said, what is in their hands, else the backpack on their back"),
    }),
    "tools/take.result.json": obj({
        "item": enum(TOLD, "What you took into your bag"),
        "from": enum(PLACES, "Where the player had it"),
        "in_bag": integer(0, 4, "How many things you carry now"),
        "free": integer(0, 4, "How many more you can carry"),
    }, ["item", "from", "in_bag", "free"]),

    "tools/give.json": obj({
        "item": enum(ITEMS, "What to hand the player from your bag; if not said, the last thing you took"),
    }),
    "tools/give.result.json": obj({
        "item": enum(TOLD, "What you handed over"),
        "to": enum(PLACES, "Where it went: the player's hands, a pocket (while they climb), their back"),
        "left_in_bag": integer(0, 4, "How many things you still carry"),
    }, ["item", "to", "left_in_bag"]),

    "tools/pick_up.json": obj({
        "item": enum(ITEMS, "What to pick up from the ground; if not said, the nearest item"),
    }),
    "tools/pick_up.result.json": obj({
        "started": boolean("You set off for it; work_ended says how it went"),
        "item": enum(TOLD, "What you go for"),
        "distance_m": number(0, 100, "How far it lies from you"),
    }, ["started", "item", "distance_m"]),

    "tools/stop_work.json": obj({}),
    "tools/stop_work.result.json": obj({
        "stopped": boolean(),
        "was": enum(["nothing"] + [t for t in TASKS if t != "following"]),
    }, ["stopped", "was"]),

    "events/session_started.json": obj({}),
    "events/session_ended.json": obj({}),
    "events/player_died.json": obj({}),
    "events/player_revived.json": obj({}),
    "events/player_hurt.json": obj({
        "affliction": enum(AFFLICTIONS, "What came on in a moment"),
        "amount_pct": pct("How much of the stamina bar it took"),
        "stamina_max_pct": pct("What the afflictions leave of the bar now"),
    }, ["affliction", "amount_pct", "stamina_max_pct"]),
    "events/player_fell.json": obj({
        "height_m": number(0, 10000, "How far the player fell"),
    }, ["height_m"]),
    "events/work_ended.json": obj({
        "reason": enum(ENDED, "How your errand for the player (picking an item up) ended"),
        "progress": integer(0, 1, "1 when you got the item"),
    }, ["reason", "progress"]),
    "events/goal_reached.json": obj({
        "goal": enum(["campfire", "peak"], "A campfire (the next part of the mountain) or the peak"),
        "biome": enum(BIOMES, "The biome of the part the run is in now"),
    }, ["goal"]),
}

# The catalogue's gi-probe refuses a Link schema file over 4096 bytes (link-invalid, too-large): one whose
# indented text is longer is written compact, the same schema.
LIMIT = 4096
for rel, doc in files.items():
    path = os.path.join(ASTRA, rel)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    text = json.dumps(doc, indent=2, ensure_ascii=False) + "\n"
    if len(text.encode("utf-8")) > LIMIT:
        text = json.dumps(doc, separators=(",", ":"), ensure_ascii=False) + "\n"
    if len(text.encode("utf-8")) > LIMIT:
        raise SystemExit(f"make-schemas: {rel} is {len(text.encode('utf-8'))} bytes even compact, over {LIMIT}")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
print(f"make-schemas: {len(files)} schemas in astra/")
