# Where her PEAK moves come from

| Row | File | Clip in it | Source | Licence |
|---|---|---|---|---|
| `pk_hand` | `clips/ual_hand.glb` (this pack) | `PickUp_Table` | Quaternius, *Universal Animation Library*, Standard (free) download, `UAL1_Standard.glb` (sha256 `69591853…ed67997`, no root motion), cut to the skeleton and this clip with astra-companion's `tools/anims/extract_glb_clips.py` | CC0 1.0 (public domain) |
| `pk_climb_up` | `clips/ual_climb_up.glb` (this pack) | `ClimbUp_1m` | Quaternius, *Universal Animation Library 2*, Standard (free) download, `UAL2_Standard.glb` (sha256 `8cee20ab…4ab88a8`, no root motion), cut the same way | CC0 1.0 (public domain) |
| `pk_climb` | `clips/pk_climb.glb` (this pack) | `Climb_Loop` | made for this pack by `tools/make-climb-clip.py` (posed by two-bone IK on the skeleton of `ual_climb_up.glb`; no other source); dedicated to the public domain | CC0 1.0 (public domain) |
| `pk_pick_up` | `builtin:nayu-anims/ual_work.glb` (compiled into the engine; nothing shipped here) | `Farm_Harvest` | Quaternius, *Universal Animation Library 2*, Standard | CC0 1.0 (public domain) |

Quaternius: <https://quaternius.com/packs/universalanimationlibrary.html>,
<https://quaternius.com/packs/universalanimationlibrary2.html>.
CC0 1.0: <https://creativecommons.org/publicdomain/zero/1.0/>.

Only CC0 clips are files of this pack. A clip under any other licence never goes into `clips/`, and a clip
the player captured from the game (Astra's capture) stays on their machine, in their own pack.
