#!/usr/bin/env python3
"""Build animpack/ into the .astrapack Astra's companion imports as this integration's game pack.

    py -I tools/make-animpack.py [out.astrapack]

The pack is animpack.toml and the CC0 clips it names under clips/ (animpack/LICENSES.md): every row plays
either one of those or one of the engine's compiled-in game moves (`builtin:nayu-anims/<file>`). A file the
pack holds but does not name, or a row naming a file it does not hold, is refused; so is a clip LICENSES.md
does not list.

The archive is the content contract's `astra.animpack` bundle (AstraPlugins spec/content/ingest-v1.md; the
engine writes the same shape, astra-companion config/animpack/ops/archive/upload.rs `bundle_json`):
animpack.toml, the clips, then astrachar.json LAST, naming every other entry with its digest and size. The
same tool as Astra for Valheim's, with clips of the pack's own. tools/make-astra-gi.sh puts it in the
release under packs/; the launcher hands it to <companion user root>/inbox/packs/astra.peak/ (astra-gi.toml's
`${astra_pack_inbox}` row) and the engine imports it from there.
"""
import hashlib
import json
import os
import re
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACK = os.path.join(ROOT, "animpack")
OWN = "astra.peak"
BUILTIN = "builtin:nayu-anims/"

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, f"{OWN}-actions.astrapack")
raw = open(os.path.join(PACK, "animpack.toml"), "rb").read()
manifest = raw.decode("utf-8")
for key, want in (("owner", f'"integration:{OWN}"'), ("uid", f'"{OWN}/actions"'), ("games", f'["{OWN}"]')):
    if not re.search(rf"^{key}\s*=\s*{re.escape(want)}", manifest, re.M):
        sys.exit(f"make-animpack: animpack.toml's {key} is not {want}")

files = re.findall(r'^file\s*=\s*"([^"]+)"', manifest, re.M)
if not files:
    sys.exit("make-animpack: animpack.toml names no clip")
own = sorted({f for f in files if not f.startswith(BUILTIN)})
bad = [f for f in own if not re.fullmatch(r"clips/[a-z0-9_]+\.glb", f) or not os.path.isfile(os.path.join(PACK, f))]
if bad:
    sys.exit(f"make-animpack: rows name files the pack does not hold as clips/<name>.glb: {', '.join(bad)}")
licences = open(os.path.join(PACK, "LICENSES.md"), encoding="utf-8").read()
unlisted = [f for f in own if f"`{f}`" not in licences]
if unlisted:
    sys.exit(f"make-animpack: LICENSES.md does not list: {', '.join(unlisted)}")
held = sorted(["clips/" + n for n in os.listdir(os.path.join(PACK, "clips"))] if os.path.isdir(os.path.join(PACK, "clips")) else [])
extra = [n for n in sorted(os.listdir(PACK)) if n not in ("animpack.toml", "LICENSES.md", "clips")] + [h for h in held if h not in own]
if extra:
    sys.exit(f"make-animpack: animpack/ holds files the pack does not ship: {', '.join(extra)}")

entries = [("animpack.toml", raw)] + [(f, open(os.path.join(PACK, f), "rb").read()) for f in own]
bundle = {
    "accessories": [],
    "body": None,
    "builtins": {},
    "character": {"dir": "", "id": f"{OWN}-actions", "name": "PEAK: hand over, pick up, climb over"},
    "excluded": [],
    "files": {name: {"sha256": "sha256:" + hashlib.sha256(data).hexdigest(), "size": len(data)} for name, data in entries},
    "format": "astra.animpack",
    "format_version": 1,
    "generator": "astra-peak tools/make-animpack.py",
    "kind": "vrm",
    "needs": [],
    "packs": [],
    "schema": 5,
}


# A model or a picture goes in STORED, as it is: the content contract's bundle check (AstraPlugins
# spec/games/manifest.md §2.7.3, gi-probe's archive-must-be-stored) refuses a pack that compresses one.
# Everything else (animpack.toml, astrachar.json) is deflated.
STORED = (".glb", ".png", ".vrm", ".jpg", ".webp", ".ktx2")


def entry(name):
    """A regular file's entry, the same on every host: Unix mode 0100644 (S_IFREG | 0644) and a fixed
    date. `writestr` with a bare name writes 0600 with no file type, which Astra's games catalogue
    reads as a link and refuses."""
    info = zipfile.ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
    info.create_system = 3
    info.external_attr = 0o100644 << 16
    info.compress_type = zipfile.ZIP_STORED if name.lower().endswith(STORED) else zipfile.ZIP_DEFLATED
    return info


tmp = out + ".part"
with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in entries:
        z.writestr(entry(name), data)
    z.writestr(entry("astrachar.json"), json.dumps(bundle, indent=1, sort_keys=True) + "\n")
os.replace(tmp, out)
print(f"make-animpack: {out} ({os.path.getsize(out)} bytes, {len(own)} clips of its own, "
      f"{len(set(files)) - len(own)} engine clips named)")
