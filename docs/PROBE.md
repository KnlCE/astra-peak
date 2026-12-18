# The measurement before her items and her climbing

What PEAK does, read from its code, and what a run showed, before Astra is given her backpack, her
items, her help and her climbing. Each line says whether it is **code** (read in the game's own
code, PEAK 1.x, `Assembly-CSharp` as installed on 2026-12-11, names checked by `members.tsv`) or
**run** (seen in a game). Nothing here comes from a guess.

## What PEAK's code says

**Alone (code).** Photon PUN: a run is offline (`PhotonNetwork.OfflineMode`) or a room; the room's
host is `PhotonNetwork.IsMasterClient`, its players `PhotonNetwork.PlayerList`. Only the host may
change a player's pockets: `Player.AddItem` returns false on anyone else, and `Player.EmptySlot`
then asks the host by RPC. In a run you are alone in, you are the host.

**An item leaving your pockets (code).** PEAK's own path, used when you eat
(`Item.Consume`): `Player.EmptySlot(slot, true)` (the host sends the new inventory to the others),
then `CharacterItems.EquipSlot(slot)` of the now empty slot. `EquipSlotRpc(slot, -1)` then destroys
the item that was in your hands (`PhotonNetwork.Destroy`). An item that cannot be pocketed is
dropped by `EquipSlot` first. With the slot already empty, `DropItemRpc` finds no prefab and spawns
nothing, so nothing is doubled.

**An item arriving (code).** PEAK's pickup path (`Item.RequestPickup` → `OnPickupAccepted`):
- `Player.AddItem(id, data, out slot)` fills the first free pocket, or your back for a backpack (when
  your back is free). It keeps the item's `ItemInstanceData`, so bites left, a rope's length and a
  backpack's contents travel with it.
- Then `EquipSlot(slot)` if you are not climbing. `GameUtils.InstantiateAndGrab` exists too, but
  keeps no data: not used.

**An item on the ground (code).** `Item.ALL_ITEMS`, `itemState` 0 = Ground. Picking it up is
`AddItem` plus `PhotonNetwork.Destroy` of the item (host only).

**A friend's helping hand (code).**
- When a scout reaches out (`CharacterGrabbing.Reach`), a climbing scout below them is pulled up. The
  game calls `DragTowards(hand, 70)` and `LimitFalling()` on the helped scout's own machine.
- PEAK also has a helping hand that is not a player, `Peak.EnviroHelpingHand`. It calls
  `CharacterGrabbing.EnviroGrab(grabPoint, 70)` on a local scout that
  `CharacterGrabbing.TargetCanBeHelped(scout, point - 1.1 m up)` (climbing, below the point).
- Her help can be that same call, with her right hand as the grab point. It uses the game's own
  mechanic, not stamina handed out from nowhere.

**Climbing (code).** `CharacterData.climbPos` / `climbNormal` (the wall point your hands are on and
its normal), `isRopeClimbing` + `heldRope` + `ropePercent` (`Rope.climbingAPI.GetPosition(percent)`),
`isVineClimbing` + `heldVine` + `vinePercent` (`JungleVine.GetPosition(percent)`).

**Your state (code).** `CharacterData.currentStamina` (0–1), `Character.GetMaxStamina() = 1 −
CharacterAfflictions.statusSum`, `currentStatuses[STATUSTYPE]`: Injury, Hunger, Cold, Poison, Crab,
Curse, Drowsy, Weight, Hot, Thorns, Spores, Web, Arrow, Petrify, FlyTrap.

## The runs

The probe needs foundation 0.10.0 or newer (`UseBones`, `HoldItem`).

**2026-12-11, first run in the game (steps 1–4).** The catalogue's astra.peak 0.3.3 on
foundation 0.10.0, with the probe build in place of the released plugin. Her model
appears: in the airport the foundation says "her: on screen … drawn 628 times". F6 and F7 put a copy of
the item in her hand and the backpack on her back, but showed two faults, fixed and seen fixed in the same
run: an item's copy carried an orange glove (each PEAK item has `Hand_R`/`Hand_L`, the points a scout holds
it by, with a glove mesh on them), and the grip did not know where the item is held. Now the gloves and the
item's particles are hidden, and the grip places the item's own `Hand_R` (a backpack: its middle) at the
`[Looks]` point. Her animation set does not declare `climbing` / `climb_speed` yet (the foundation warns,
and keeps them).

The probe ships in the plugin, off. To run it, set `[Probe] Enabled = true` in the profile's
`BepInEx/config/astra.peak.cfg`. In a **solo** run on the mountain:

| # | Do | Look for | Result |
|---|---|---|---|
| 1 | F10 once | `astra.peak.items.tsv` written; "missing names" empty | **yes** (12-11): 194 items, none missing |
| 2 | stand on the beach | `[probe] alone=True` and its four facts | **yes** in the airport of a local game: `alone=True (offline=True inRoom=True master=True players=1)` |
| 3 | an item in your hands, F6 | the item in her right hand, moving with her arm (grip: `[Looks] HandGrip/HandTurn`, read live) | **yes** after the glove fix: the passport held by its edge at her hip |
| 4 | F7 | a backpack on her back (`[Looks] BackGrip/BackTurn`, read live) | **yes** after the anchor fix: on her back, bedroll down; `Backpack/Mesh_Worn` drawn |
| 5 | food in your hands, F5, then F9 | gone from your hands and pockets, then back in your hands with its data | **yes** (12-11): Trail Mix (73), Granola Bar (33), Sports Drink (71), each back into the same slot with its `ItemInstanceData`. Food of more than one bite was not found in that run: not seen |
| 6 | a backpack with things in it on your back, empty hands, F5, F9 | your back empty, then the backpack back with the same things | **yes** (12-11): Backpack (6) off your back and back again |
| 7 | climb a wall, a rope, a vine | `[probe] wall pos=… normal=…` every 0.3 m; `rope …`/`vine … at` | **yes** for a wall (105 lines) and a rope (3495 lines); no vine on that run |
| 8 | climb below her hand, hold F11 | pulled up toward her hand; no fall | **yes**: PEAK's `EnviroGrab` pulls the scout. Unlimited it was a cheat: now only her hand above you within 2.5 m, for 1 s, then 20 s rest |
| 9 | (co-op, if a friend is on) F5 | `not alone`: nothing taken | not run (no friend on) |
| 10 | she stands stuck (a bush, a rock), F4 | `[probe] around her`: each collider by her, nearest first: name, parent, kind, `TRIGGER`, layer, size | not run yet |
| 11 | she hangs in the air on a rock top (the follower's 3 s fall teleport), no key | `[air] frame N`: her feet, and what the follower's ground ray (from +0.45 m, 1.05 m down) and the same ray from +1.5 m meet: collider, parent, layer, `y`, `normal.y`; the first ten frames, then four a second, at most 40 lines a fall | not run yet |

**2026-12-11, second run in the game.** What else the run showed:
- **F8 is the foundation's own show/hide key** (`[General] Toggle`). The probe's take key was F8 too:
  she vanished, and in games-only mode the engine left 8 s later and never came back. The take key is F5
  now; the engine leaving is the foundation's to fix.
- **What she carries must show on her**: an item taken showed nowhere until F6/F7. The probe shows its
  bag's last backpack on her back and its last other item in her hand.
- **Her bones, found in the game**: at rest +X her left, +Y up, +Z behind her (a backpack at −Z sat on her
  front). Her right hand's thumb points −Z, its fingers −X. A scout-sized item is too big for her: 0.6 in
  her hand, 0.75 on her back. An item is held by the middle of what is drawn of it, its longest side along
  her thumb: a bottle sits in her fist.
- **Her climb**: with her feet straight below her hands she sank into a slope; with her feet on your own
  trail and her body leaning along it she lay flat in the air under an overhang. Now her body stays within
  15° of upright, off the rock by `[Climb] WallGap`, and an overhang moves all of her out.
- **The scout's climb, captured for her** (`CaptureWhile`), plays (a 21 s take, 635 frames). It carries the
  scout's whole lean along the rock: its hips are up to 49° off upright (22° on average), so on top of her
  own lean she lay in the air. Its hips made upright (only their turn about up kept): better, but still rough. A clean take (5–8 s of a straight climb) is still owed; the captured clip
  never leaves the player's machine.
- **No Studio inside a game** (by design, the engine's bridge.md): a captured clip is answered in Astra,
  or by hand in the pack's `animpack.toml`.
- **She stuck in a bush** while you ran: the foundation's follower (0.10.0), being fixed there.

**2026-12-19, her light at night (`PeakSky`).** Foundation 0.11.5 with `UseAmbient`, the probe on, a solo run
started without a key (`start` written into `astra.peak.probe-commands.txt`, twice: the menu's solo game,
then the kiosk), the hours set with `hour N`, the scout turned to her with `face`:
- **PEAK's night is in its sky colours, not in the scene's ambient.** At 23:00 the scene's ambient
  (`RenderSettings.ambientLight`, Flat) is 0.78/0.87/1.21, as bright as at noon (0.98). The sky colours
  against noon (linear luminance, top/middle/bottom): 0.004/0.019/0.086 at 23:00, 0.59/0.68/0.42 at 19:00,
  0.35/0.65/0.52 at 06:00, 1 at 09:00.
- **Her ambient**: 1.77 at 09:00 with `PeakSky` and with the scene's alone (the same); 0.05 at midnight with
  `PeakSky`, 1.88 with the scene's alone. At 19:00 0.69, at 06:00 1.04: no jump between the hours.
- **On the screen**, the beach at midnight, one frame, only `[Light] SkyAmbient` changed between the two
  shots: her white jacket 3.2 times as bright as the sand beside her with the scene's ambient (she glowed),
  1.4 times with `PeakSky` (1, 1). At 19:00 her jacket 0.37 against a cream suitcase beside her at 0.39.
  The moon and PEAK's `CharacterLight` by the scout light her more at night than the ambient left: a
  smaller gain or a steeper curve hardly darkens her further, so the defaults stay 1 and 1.
- **No `[Look]`, no look**: the plugin does not call `UseLook`, so the light message carries none, as
  before 0.11.4.
