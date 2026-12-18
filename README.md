# Astra for PEAK

A game integration that makes **Astra** climb [PEAK](https://store.steampowered.com/app/3527290/PEAK/)
with you. It runs on the Astra Unity foundation (`astra-bepinex`), which already draws her inside the
game, lit by its sun and hidden by its rocks. This plugin adds what is specific to PEAK:

- she accompanies **your** scout (`Character.localCharacter`), never another player's;
- she is **about as tall as your scout** (sized to it; `Astra.Scale` in the config overrides it);
- she **walks the mountain** on its terrain and **climbs after you along your own climb**: where your
  hands were on the rock, a couple of metres below you, facing it, and over the top where you got off
  (lifted at the edge while she climbs over it, onto ground she can stand on). Where there is no climb of yours to follow she waits at the
  foot of the wall and **leaps up to you** in a real arc once you stand on top — and down to you the same
  way, on an arc her body clears, never through the rock;
- at night she is **as dark as the mountain**: PEAK darkens it with sky colours of its own while the
  scene's ambient stays as bright as by day, so the plugin gives the foundation her ambient from PEAK's
  sky (`[Light] SkyAmbient`, `SkyCurve`; 0 = the scene's as it is). By day she is lit as before;
- she tells her animation set the raw facts `climbing` and `climb_speed`. An animation pack decides
  what that looks like, so no code change is needed when one ships a climbing animation;
- **she carries things for you**, in a run you are alone in, when you ask her through Astra (below,
  "What her AI can do"): she takes an item or your whole backpack (it weighs nothing on you then),
  hands it back exactly as it was (food half eaten, a backpack with everything in it), and picks items
  up from the ground. What she carries shows on her: a backpack on her back, the item she just took in
  her hand;
- her own moves for handing over, picking up, climbing (hand over hand, at the pace she rises, so a hand
  on the rock stays put on it, her body along the rock's face) and climbing over the edge (hands on the
  edge, a knee up, standing up, moved by the same curves the clip was posed for): a game pack of CC0
  clips (`animpack/`; the climb and the climb over are this repository's own, `tools/make-climb-clip.py`),
  on whatever character she wears;
- **PEAK's own climb, for her** (opt-in): switch capture on for PEAK in Astra (Parameters › Games),
  then climb. Each climb of 1.5 to 60 seconds (at most three per game run) is recorded from your scout
  — from a moment after you grab on, so the jump at the wall is not in it, and without your looking
  around — and offered to Astra, which asks you whether to use it for `climbing` ([Use for climbing]
  / [Keep] / [Discard]). With capture off nothing is recorded. An Astra that tells a running game
  (`capture-live`) starts or stops capturing the moment you flip the switch, and switching it off
  mid-climb keeps nothing of that climb; with an older Astra the switch takes effect from the
  game's next start. A captured clip is PEAK's animation: it never leaves your machine, and Astra
  will not export it. Needs the Astra foundation 0.8.0 or newer (beside an older one this plugin is
  not loaded; BepInEx says so in its log).

Only you see her; your co-op friends do not. PEAK has no anti-cheat; never use BepInEx mods in
games that have one.

## Parameters

| name | type | meaning |
|---|---|---|
| `climbing` | bool | she is on a wall, a rope or a vine (climbing after you) |
| `climb_speed` | float | how fast she climbs, metres a second along your climb |

Tokens (raised once): `take`, `give`, `pick_up` (her errands below), `climb_up` (over the edge at the top).

## What her AI can do (Astra Link)

With Link on for PEAK in Astra, her AI is told the run (the biome, the mountain's part, your stamina and
afflictions, what you hold on to, your height, how many things she carries) and what happens (a hurt, a
long fall, your death and revival, a campfire, the peak). Its tools:

| tool | what | changes your run |
|---|---|---|
| `move` | climb with you, wait, or walk up to you | no |
| `get_status` | your stamina and your two worst afflictions | no |
| `player_items` | what is in your hands, pockets and on your back | no |
| `bag_contents` | what she carries (four places) and what she does | no |
| `take` | an item of yours (or your backpack) into her bag | yes |
| `give` | an item from her bag back to you | yes |
| `pick_up` | she goes for an item on the ground; `work_ended` says how it went | yes |
| `stop_work` | she stops her errand and climbs with you again | no |

The three that change your run work only when you ask, only in a run you are alone in (with a friend in
it they refuse: `not_alone`), and only with "She may act in the game" switched on in Astra. Items are
named as PEAK shows them; a poisonous mushroom goes by the harmless one's name, as in the game. Her bag
lasts one run.

## Install with Astra

Paste this repository's address into Astra's **Games** tab:

```
https://github.com/mihailinl/astra-peak
```

Astra fetches the latest release's `astra-gi.zip`, installs it into a profile of its own and
launches PEAK with it when you press Play — steps 1-4 below, done for you, including the Proton
override. Integrations are not reviewed by Astra and are always shown as **Experimental**.

### With your own mods

If you play PEAK with mods from r2modman, Gale or Thunderstore Mod Manager, an Astra that knows
how can start PEAK under your mod manager's BepInEx and add herself to it: your profile, your mods
and their settings stay as they are, and Astra's own plugins keep their settings in Astra's
profile. Pick the profile on PEAK's row in **Games**. Without that choice, or if your profile is
gone or broken, Astra plays PEAK on her own, as before. This needs a mod manager's BepInEx 5.4
(BepInExPack_PEAK); the integration declares it in `[integration.mods]` of `astra-gi.toml`.

## Install (by hand, until the Astra marketplace installs it)

1. BepInEx 5 (x64) in the PEAK folder, from a mod manager ("BepInExPack" for PEAK) or by hand.
2. The Astra foundation in `PEAK/BepInEx/plugins/Astra/`.
3. This plugin, `AstraPeak.dll` and `astra-item.json`, in `PEAK/BepInEx/plugins/AstraPeak/`.
4. On Linux (Proton), the Steam launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%`.

The Astra app must be running: she leaves your desktop for the game when PEAK starts, and comes
back when it closes.

## Build

No game folder needed: every game type (`Character`, `CharacterData`) is reached by NAME at run
time through the Astra SDK's `Astra.Sdk.GameType`, never compiled against — this builds from
public packages alone (the Astra SDK, `BepInEx.Core`, `UnityEngine.Modules`).

```bash
dotnet build -c Release
```

A tagged push (`v*`) builds and publishes `astra-gi.zip` to a GitHub release through
`.github/workflows/release.yml`. To build the same zip locally (no CI, for testing the layout):

```bash
# once: unpack the pinned BepInEx release beside this repo's own Release build
curl -LO https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip
unzip BepInEx_win_x64_5.4.23.5.zip -d bepinex-dist
# the Astra foundation: its runner release, unpacked (BepInEx/plugins/Astra/ and chain/)
curl -LO https://github.com/mihailinl/astra-bepinex/releases/download/v0.11.3/astra-gi.zip
unzip astra-gi.zip -d foundation && rm astra-gi.zip
FOUNDATION_DIR=foundation tools/make-astra-gi.sh
```

The capture (`CaptureWhile`) needs the Astra SDK **0.8.0** (the project pins `[0.8.0,1)`), released
as part of astra-bepinex v0.8.0: the release workflow and `packages.lock.json` build against that
published package.

## Contributing

PRs welcome. The rules are the foundation's:

- send raw facts, never animation names for movement;
- never touch rendering;
- keep the plugin small.

`MountainBrain.cs` is where her movement on the mountain lives.

License: MIT.
