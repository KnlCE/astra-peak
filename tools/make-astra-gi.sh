#!/bin/bash
# Lay out astra-gi.zip LOCALLY exactly as GAME-INTEGRATION-MANIFEST.md §3/§5 describe, from a local
# foundation build and a local BepInEx distribution — no CI needed to test the layout.
#
# Usage: tools/make-astra-gi.sh
#   FOUNDATION_DIR=<dir>   the foundation's runner release (astra-bepinex's astra-gi.zip) unpacked:
#                          its BepInEx/plugins/Astra/ and its chain/ are taken from there
#                          (default: ../astra-bepinex/artifacts/foundation-mono)
#   BEPINEX_DIST=<dir>     an unpacked BepInEx_win_x64_5.4.23.5.zip (default: ./bepinex-dist)
#   CONFIG=<Debug|Release> this repo's own build configuration to ship (default: Release)
#
# .github/workflows/release.yml does the same layout in CI, from a BepInEx zip and the foundation's
# runner release, both downloaded and verified by digest.
set -euo pipefail
cd "$(dirname "$0")/.."

ASSEMBLY_NAME=AstraPeak
PLUGIN_FOLDER=AstraPeak
TFM=netstandard2.1
CONFIG=${CONFIG:-Release}

FOUNDATION_DIR=${FOUNDATION_DIR:-../astra-bepinex/artifacts/foundation-mono}
BEPINEX_DIST=${BEPINEX_DIST:-./bepinex-dist}

for need in "$FOUNDATION_DIR/BepInEx/plugins/Astra/Astra.Unity.dll" "$FOUNDATION_DIR/chain/Astra.Chain.dll" "$FOUNDATION_DIR/chain/Astra.Chain.Hooks.dll" "$BEPINEX_DIST/BepInEx/core/BepInEx.dll" "bin/$CONFIG/$TFM/$ASSEMBLY_NAME.dll"; do
  [ -f "$need" ] || { echo "make-astra-gi.sh: missing '$need' — build the foundation (tools/pack.sh in astra-bepinex), unpack BepInEx into BEPINEX_DIST, and 'dotnet build -c $CONFIG' this repo first" >&2; exit 1; }
done

OUT=$(mktemp -d)
trap 'rm -rf "$OUT"' EXIT

mkdir -p "$OUT/BepInEx/core" "$OUT/BepInEx/plugins/$PLUGIN_FOLDER" "$OUT/licenses"

# BepInEx 5's core (preloader, Harmony, …) — never its config: BepInEx writes BepInEx.cfg itself
# on first run, with its own real defaults.
cp -r "$BEPINEX_DIST/BepInEx/core/." "$OUT/BepInEx/core/"

# The foundation — one copy; every integration's zip bundles it (manifest §5).
cp -r "$FOUNDATION_DIR/BepInEx/plugins/Astra" "$OUT/BepInEx/plugins/Astra"
# Its chain loader, for a Play with the player's own mods ([integration.mods] in astra-gi.toml).
cp -r "$FOUNDATION_DIR/chain" "$OUT/chain"

# This integration's own build.
cp "bin/$CONFIG/$TFM/$ASSEMBLY_NAME.dll" "$OUT/BepInEx/plugins/$PLUGIN_FOLDER/"
cp "bin/$CONFIG/$TFM/astra-item.json" "$OUT/BepInEx/plugins/$PLUGIN_FOLDER/"

# Beside the exe: Doorstop's proxy (verified by the digest astra-gi.toml pins) and our own
# doorstop_config.ini (shipped with enabled = false — see that file's own comment).
cp "$BEPINEX_DIST/winhttp.dll" "$OUT/winhttp.dll"
cp doorstop_config.ini "$OUT/doorstop_config.ini"

# Licences for everything bundled (manifest §2): this integration's own, BepInEx's LGPL-2.1 (with
# a link to its source), and the foundation's MIT. Not named by any [[files]]/[[game_files]] row,
# so Astra's installer ignores them — they ship in the zip for compliance, and
# astra-gi.toml's [integration].license is what Astra shows on the consent sheet.
cp LICENSE "$OUT/licenses/astra-peak-LICENSE.txt"
cp licenses/BepInEx-LICENSE.txt "$OUT/licenses/BepInEx-LICENSE.txt"
cp licenses/astra-foundation-LICENSE.txt "$OUT/licenses/astra-foundation-LICENSE.txt"

cp astra-gi.toml "$OUT/astra-gi.toml"
# What [integration.link] names: the context, tool and event schemas and the skill (Astra Link).
cp -r astra "$OUT/astra"
# Her game pack (animpack.toml and its CC0 clips), which the ${astra_pack_inbox} row of astra-gi.toml
# hands to the companion. `py` is the Windows launcher; python3 there may be the Store's stub.
mkdir -p "$OUT/packs"
PYA=$(command -v python3 >/dev/null && python3 -c 'pass' 2>/dev/null && echo python3 || echo py)
"$PYA" -I tools/make-animpack.py "$OUT/packs/astra.peak-actions.astrapack"

rm -f astra-gi.zip
( cd "$OUT" && zip -qr - . ) > astra-gi.zip
echo "wrote $(pwd)/astra-gi.zip:"
unzip -l astra-gi.zip
