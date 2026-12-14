#!/usr/bin/env python3
"""Check this integration's Astra Link declaration against the spec, before anyone else does.

    py -I tools/check-link.py [path to an AstraPlugins checkout]   (default: ../AstraPlugins, or ASTRA_PLUGINS)

What it checks, with the spec's own schemas and validator (AstraPlugins spec/games/schemas,
tools/schemalite.py):
  - astra-gi.toml passes manifest.schema.json;
  - every schema [integration.link] names exists and passes the data-schema profile, and the context,
    every tool's result and every event's data the AI profile too (link-v1.md section 6), and every one is
    within the 4096 bytes gi-probe allows a schema file;
  - the skill file is within 16 KiB and STARTS WITH ITS FRONTMATTER (name, description): without it
    Astra drops the whole Link table without a word (found with Valheim's integrations, 2026-12-11);
  - at most 16 tools (24 with a game tool), each description fits beside Astra's prefix, a stops tool
    when there is a game tool, every stops tool low;
  - the words PeakLink.cs and PeakPlayer.cs say are exactly the schemas' enums (a word in one place only
    would be bad_result at the daemon), and the item words are one list in tools/told-items.txt, ItemWords.cs
    and every schema that names an item.
Exit 0 when everything passes, 1 otherwise.
"""
import json
import os
import re
import sys
import tomllib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PLUGINS = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.environ.get("ASTRA_PLUGINS", os.path.join(ROOT, "..", "AstraPlugins")))
SCHEMAS = os.path.join(PLUGINS, "spec", "games", "schemas")
if not os.path.isfile(os.path.join(PLUGINS, "tools", "schemalite.py")):
    sys.exit(f"check-link: no AstraPlugins checkout at {PLUGINS} (give its path, or set ASTRA_PLUGINS)")
sys.path.insert(0, os.path.join(PLUGINS, "tools"))
import schemalite  # noqa: E402

failures = []


def check(ok, what):
    print(("PASS " if ok else "FAIL ") + what)
    if not ok:
        failures.append(what)


def valid(doc, schema):
    try:
        schemalite.validate(doc, schema)
        return True, ""
    except schemalite.SchemaError as e:
        return False, str(e)


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def src(name):
    with open(os.path.join(ROOT, name), encoding="utf-8") as f:
        return f.read()


manifest_schema = load_json(os.path.join(SCHEMAS, "manifest.schema.json"))
data_profile = load_json(os.path.join(SCHEMAS, "link-v1-data-schema-profile.schema.json"))
ai_profile = load_json(os.path.join(SCHEMAS, "link-v1-ai-data-profile.schema.json"))
ended_path = os.path.join(SCHEMAS, "link-v1-work-ended-data-profile.schema.json")
ended_profile = load_json(ended_path) if os.path.isfile(ended_path) else None

with open(os.path.join(ROOT, "astra-gi.toml"), "rb") as f:
    manifest = tomllib.load(f)
ok, why = valid(manifest, manifest_schema)
check(ok, "astra-gi.toml passes manifest.schema.json" + (f": {why}" if why else ""))

link = manifest.get("integration", {}).get("link")
check(link is not None, "astra-gi.toml has [integration.link]")
link = link or {}

named = []  # (path, the stricter profile or None, its name, what)
if "context" in link:
    named.append((link["context"], ai_profile, "the AI profile", "the context"))
for t in link.get("tools", []):
    named.append((t["params"], None, None, f"tool {t['name']}: params"))
    named.append((t["result"], ai_profile, "the AI profile", f"tool {t['name']}: result"))
for e in link.get("events", []):
    if "data" in e:
        named.append((e["data"], ai_profile, "the AI profile", f"event {e['name']}: data"))
        if e["name"] == "work_ended" and ended_profile is not None:
            named.append((e["data"], ended_profile, "the work-ended profile", f"event {e['name']}: data"))

for rel, stricter, stricter_name, what in named:
    path = os.path.join(ROOT, rel)
    if not os.path.isfile(path):
        check(False, f"{what}: {rel} exists")
        continue
    doc = load_json(path)
    ok, why = valid(doc, data_profile)
    check(ok, f"{what}: {rel} passes the data-schema profile" + (f": {why}" if why else ""))
    if stricter is not None:
        ok, why = valid(doc, stricter)
        check(ok, f"{what}: {rel} passes {stricter_name}" + (f": {why}" if why else ""))

if "skill" in link:
    path = os.path.join(ROOT, link["skill"])
    exists = os.path.isfile(path)
    check(exists and os.path.getsize(path) <= 16 * 1024, f"the skill {link['skill']} exists and is within 16 KiB")
    text = open(path, encoding="utf-8").read() if exists else ""
    m = re.match(r"---\r?\n(.*?)\r?\n---\r?\n", text, re.S)
    front = m.group(1) if m else ""
    check(bool(m) and re.search(r"^name:\s*\S", front, re.M) and re.search(r"^description:\s*\S", front, re.M),
          f"the skill {link['skill']} starts with its frontmatter (name, description)")

tools_decl = link.get("tools", [])
tool_cap = 24 if any(t.get("danger") == "game" for t in tools_decl) else 16
check(len(tools_decl) <= tool_cap, f"at most {tool_cap} tools")
for t in tools_decl:
    room = 200 - len(f"[From {manifest['integration']['name']}, a game integration] ")
    check(len(t.get("description", "")) <= room, f"tool {t['name']}: its description fits beside Astra's prefix (<= {room} characters)")
if any(t.get("danger") == "game" for t in tools_decl):
    check(any(t.get("stops") is True for t in tools_decl), "a game tool is there, so is a stops = true tool")
check(all(t.get("danger") == "low" for t in tools_decl if t.get("stops") is True), "every stops tool is low")

# Every tool PeakLink registers is declared, and every declared tool is registered.
link_src = src("PeakLink.cs")
registered = re.findall(r'\.Tool\("([a-z_]+)"', link_src)
check(sorted(registered) == sorted(t["name"] for t in tools_decl), f"PeakLink's tools {sorted(registered)} are the declared ones")
said = set(re.findall(r'link\.Event\("([a-z_]+)"', link_src))
declared_events = {e["name"] for e in link.get("events", [])}
check(said <= declared_events, f"every event PeakLink says is declared ({sorted(said - declared_events)} not)")

# The words: PEAK's afflictions (PeakPlayer.Status, said by PeakLink.Word) and biomes (PeakLink.BiomeWord).
status = re.search(r"public enum Status \{ ([A-Za-z, ]+) \}", src("PeakPlayer.cs")).group(1).split(", ")
words = [re.sub(r"(?<!^)(?=[A-Z])", "_", s).lower() for s in status]
ctx = load_json(os.path.join(ROOT, "astra", "context.json"))["properties"]
check(ctx["worst_affliction"]["enum"] == ["none"] + words, "PeakPlayer.Status is the context's worst_affliction enum")
status_result = load_json(os.path.join(ROOT, "astra", "tools", "get_status.result.json"))["properties"]
check(status_result["worst_affliction"]["enum"] == ["none"] + words, "PeakPlayer.Status is get_status' worst_affliction enum")
check(status_result["second_affliction"]["enum"] == words, "PeakPlayer.Status is get_status' second_affliction enum")
hurt = load_json(os.path.join(ROOT, "astra", "events", "player_hurt.json"))["properties"]
check(hurt["affliction"]["enum"] == words, "PeakPlayer.Status is player_hurt's affliction enum")
biome_case = re.search(r"static string BiomeWord\(\).*?switch \(b\)\s*\{(.*?)return b;", link_src, re.S).group(1)
biomes = re.findall(r'case "([a-z]+)":', biome_case) + ["unknown"]
check(ctx["biome"]["enum"] == biomes, "PeakLink.BiomeWord's biomes are the context's biome enum")
goal = load_json(os.path.join(ROOT, "astra", "events", "goal_reached.json"))["properties"]
check(goal["biome"]["enum"] == biomes, "PeakLink.BiomeWord's biomes are goal_reached's biome enum")
goals = sorted(set(re.findall(r'\.Set\("goal", "([a-z_]+)"\)', link_src)))
check(goals == sorted(goal["goal"]["enum"]), "PeakLink's goals are goal_reached's goal enum")
task = re.search(r'string Task => (.*?);', link_src).group(1)
tasks = sorted(set(re.findall(r'"([a-z_]+)"', task)))
bag = load_json(os.path.join(ROOT, "astra", "tools", "bag_contents.result.json"))["properties"]
check(sorted(bag["task"]["enum"]) == tasks, "PeakLink.Task's words are bag_contents' task enum")
stop = load_json(os.path.join(ROOT, "astra", "tools", "stop_work.result.json"))["properties"]
check(sorted(stop["was"]["enum"]) == sorted(["nothing"] + [t for t in tasks if t != "following"]), "stop_work's was enum is nothing + PeakLink.Task's words but following")

# The items: one list (tools/make-items.py) in the C# and in every schema; "other" only where she tells.
items = [w for w in open(os.path.join(ROOT, "tools", "told-items.txt"), encoding="utf-8").read().split() if w]
cs_items = re.findall(r'^\s*"([a-z0-9_]+)",\s*$', src("ItemWords.cs"), re.M)
check(cs_items == items, "ItemWords.cs holds exactly tools/told-items.txt")
check(len(items) == len(set(items)) and "other" not in items and "none" not in items, "the item words are unique and neither 'other' nor 'none'")
told = items + ["other"]


def props(rel):
    return load_json(os.path.join(ROOT, "astra", rel))["properties"]


for tool in ("take", "give", "pick_up"):
    check(props(f"tools/{tool}.json")["item"]["enum"] == items, f"{tool}'s item enum is the item list")
    check(props(f"tools/{tool}.result.json")["item"]["enum"] == told, f"{tool}'s result item enum is the item list and other")
slots = ["pocket_1", "pocket_2", "pocket_3", "back"]
check(props("tools/player_items.result.json")["hands"]["enum"] == ["none"] + slots, "player_items' hands enum is none and the slots")
for key in slots:
    check(props("tools/player_items.result.json")[key]["enum"] == ["none"] + told, f"player_items' {key} enum is none, the item list and other")
# What PlayerItems answers, as the daemon would check it: hands names the selected slot, whose field has the item.
items_result = load_json(os.path.join(ROOT, "astra", "tools", "player_items.result.json"))
for answer in ({"hands": "pocket_2", "pocket_1": "none", "pocket_2": "rope_spool", "pocket_3": "bandages", "back": "backpack"},
               {"hands": "back", "pocket_1": "none", "pocket_2": "none", "pocket_3": "none", "back": "backpack"},
               {"hands": "none", "pocket_1": "trail_mix", "pocket_2": "none", "pocket_3": "none", "back": "none"}):
    ok, why = valid(answer, items_result)
    check(ok, f"a player_items answer with hands = {answer['hands']} passes its result schema {why}")
check(not valid({"hands": "rope_spool", "pocket_1": "none", "pocket_2": "rope_spool", "pocket_3": "none", "back": "none"}, items_result)[0],
      "an item word in player_items' hands (the old answer) does not")
check(re.search(r'd\.Set\("hands", Hands\(\)\)', link_src) is not None and '"pocket_" + (slot + 1)' in link_src,
      "PeakLink's player_items says the selected slot in hands")
for n in range(1, 5):
    check(bag[f"item_{n}"]["enum"] == told, f"bag_contents' item_{n} enum is the item list and other")
places = sorted(set(re.findall(r'"(hands|pocket|back)"', link_src)))
check(places == sorted(props("tools/take.result.json")["from"]["enum"]) == sorted(props("tools/give.result.json")["to"]["enum"]),
      f"PeakLink's places {places} are take's from and give's to enums")
ended = props("events/work_ended.json")["reason"]["enum"]
said_ended = set(re.findall(r'EndWork\("([a-z_]+)"', link_src))
check(said_ended <= set(ended), f"every reason PeakLink.EndWork says is work_ended's ({sorted(said_ended - set(ended))} not)")
game_tools = [t["name"] for t in tools_decl if t.get("danger") == "game"]
check(all(re.search(r'\.Tool\("%s", a => Game\(' % name, link_src) for name in game_tools),
      f"every game tool {game_tools} runs through PeakLink.Game (alone, acts, drawn)")
check(any(e["name"] == "work_ended" and not e.get("speaks") for e in link.get("events", [])) if game_tools else True,
      "work_ended is declared, without speaks")

# gi-probe (the catalogue's check) refuses a Link schema file over 4096 bytes: link-invalid, too-large.
for dirpath, _, names in os.walk(os.path.join(ROOT, "astra")):
    for name in sorted(n for n in names if n.endswith(".json")):
        path = os.path.join(dirpath, name)
        size = os.path.getsize(path)
        check(size <= 4096, f"{os.path.relpath(path, ROOT).replace(os.sep, '/')} is within gi-probe's 4096 bytes ({size})")

print()
if failures:
    print(f"check-link: {len(failures)} FAILED")
    sys.exit(1)
print("check-link: all passed")
