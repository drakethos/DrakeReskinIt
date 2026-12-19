# Pigments: colors you gather, mix and spend (design plan v2)

Status: plan, nothing built. Target: ReskinIt 1.1 (after 1.0). Today a reskin costs one fixed item per Apply (`CostItem` x `CostAmount`).

## What other games do, and what we take from it

| Game | What it does | What we take |
|---|---|---|
| Guild Wars 2, ESO | A dye is found once, then that color is yours forever, with a swatch palette that fills in. | The *collecting* feeling: a palette that grows as you explore, and a locked swatch that tells you where to find it. |
| FFXIV | A dye is a consumable item, one per use. | The *spending* feeling: color costs something real, so choices matter. |
| Terraria, Minecraft | Dyes come from ingredients (flowers, berries), and you mix them into new colors. | Mixing: you do not buy "red", you gather what makes red. Valheim already has the berries. |
| Animal Crossing, Stardew | Free recoloring, but variants are earned or found. | Rewards for exploring, not grinding. |

Our hybrid: **discover once (collect), spend small amounts each Apply (consume), mix from gathered pigments (craft).** Discovery and spending are separate on purpose, so a rich palette does not mean an expensive habit.

## The loop a player feels

1. You pick a color in the picker. A cost line updates live: "2x Coal, 1x Raspberries".
2. Swatches you cannot make yet are dimmed, with the reason on hover: "Needs Blueberries (not found yet)". Same style as locked looks today.
3. The first time you hold a pigment item, its channel is **discovered**: that part of the wheel unlocks permanently (per character).
4. Apply spends the pigments once. Reset is free. A free **Dye Remover** is just Reset.

## Pigment channels (everything configurable)

The channel list, the item for each channel, the amount per color step, and which channels exist at all are all server config entries (synced like the rest). The table below is only the default. A server can swap Stone for Flint, drop cyan, or add a modded item without a new release.

Chosen with you. "Seen in tests" means the prefab name already appears in this project's tests; the rest still need a check in game before we rely on them.

| Channel | Item (prefab) | Check |
|---|---|---|
| black | Coal (`Coal`) | seen in tests |
| red | Raspberries (`Raspberry`) | seen in tests |
| blue | Blueberries (`Blueberries`) | seen in tests |
| yellow | Dandelion (`Dandelion`) | confirm in game |
| gray | Stone (`Stone`) | confirm in game |
| cyan | Greydwarf Eye (`GreydwarfEye`) | confirm in game |
| green | Necktail (`NeckTail`) | confirm in game |
| white | Feathers (`Feathers`) | confirm in game |

Cloudberries (`Cloudberry`) and Thistle (`Thistle`) are in the tests too and stay available as extra or alternate pigments (for example a deeper yellow or orange).

Why it works: red, blue and black are early meadows and black forest finds. Yellow and the creature and mining colors (gray, cyan, green) come from exploring and fighting, so **your palette tells your story**: a player who has never killed a Neck has no way to make green yet.

## Cost: thresholds in ranges (instead of a smooth formula)

A smooth formula gives costs like "3.4 Coal", which feels fiddly. Instead, each channel's strength (0 to 1, from the chosen color) falls into a **range**, and each range has a fixed amount. Defaults, all config:

| Strength range | Amount per channel | Feels like |
|---|---|---|
| 0.00 to 0.15 | 0 | too faint to count, free |
| 0.15 to 0.40 | 1 | a hint of the color |
| 0.40 to 0.70 | 2 | a solid tint |
| 0.70 to 1.00 | 4 | a full, saturated color |

- Written in config as `bands = 0.15:0, 0.40:1, 0.70:2, 1.00:4` (upper bound : amount). A server can add, remove or move bands.
- Hue is split between the two nearest primaries first, then each channel's strength is banded on its own.
- The item size multiplier (helmet x1, chest x2, and so on) applies after banding.
- Glow and shine use the same idea: their 0 to 15 steps fall into bands too (for example steps 1 to 5 cost 1 spark, 6 to 10 cost 2, 11 to 15 cost 4).
- Easy to read, easy to balance, and the live cost line only jumps at a band edge, which is a nice moment in the picker ("one more notch costs a Stone").

## Looking items up in the game's own item data

No Jotunn needed. The cost system asks the game's item database, the same way `ReskinCost` already does:

- **Find the item** with `ObjectDB.instance.GetItemPrefab(name)`, then `ItemDrop.m_itemData.m_shared`. Mods register their items into `ObjectDB` too, so **modded items work as pigments** with no extra code. A typo in config is caught with a clear log line, like the existing `CostItem` warning today.
- **Show it properly:** the cost line and the locked-swatch tooltips use the item's own localized name and icon, not a string we typed.
- **Count it correctly:** the same lookup gives the item's shared name (what the inventory counts and removes by), so renamed or reskinned stacks still pay correctly.
- **Optional, fun idea: auto-pigment.** An item can name its own color in config (`Blueberries = blue`), or we derive a dye color from the item's icon (the dominant color of its sprite), so any clearly colored item can be a pigment. Off by default; the explicit table always wins.
- The lookup is cached per world load, so it costs nothing while the player picks colors.

## Server modes (one config switch, `CostMode`)

- **Flat**: today's single item cost. Default, so nothing changes for anyone.
- **Pigments**: the formula above, no discovery gate.
- **Palette**: Pigments plus the discovery gate (locked swatches).

## Fun extras (small, optional, later)

- **Pigment pouch**: while a dye item stays in your inventory it counts, so no extra UI.
- **Preset cost preview**: loading a preset shows what it would cost *now*.
- **Set discount**: applying one look to a whole set at once costs a little less (ties to the outfit-preset idea).
- **Rare pigments**: boss and biome drops that unlock a shine or glow *tier* beyond the default cap.

## What has to change in the code

1. **Multi-item cost** (the one real chunk of work): `ReskinCost` takes one item. It needs a list of (item, amount), a clear cost line, and pay-all-or-nothing. RenameIt's `InventoryCost` has the same TODO, so this belongs in a shared Libs helper (minor Libs bump, one README line).
2. **Config**: section `05 - Cost` gains `CostMode`, `DyeCostScale`, the channel table, size multipliers, glow and shine items. All server-synced like the rest.
3. **Picker**: a live cost line (already exists, grows to several lines), dimmed swatches with reasons, and a per-channel "discovered" check reusing the existing discovery code.
4. **Tests**: formula unit tests via hooks (black costs only coal, red only raspberries, white free, a mix costs both), pay-all-or-nothing with one dye missing, `Flat` unchanged, Palette gating, glow and shine surcharges.

## Rollout

1. **1.0**: ship as it is. Dyes are not needed for it.
2. **1.1a**: multi-item cost in Libs + `CostMode = Flat | Pigments`. No gating yet. Easy to ship and easy to balance.
3. **1.1b**: Palette (discovery gate) and the glow and shine surcharges.
4. **Later**: rare pigments, set discount.

## The four earlier questions, answered by this plan

1. Gate, price, or both? **Both**, but optional per server (`Palette` mode).
2. White item? **Feathers** by default, one config line to change.
3. Near-white free? **Yes.**
4. Charged when? **Per Apply**, never while you drag the picker.

## Decided

- Discovery is **per character**, like looks today.
- No signature pigment.
- Pigments are items in your backpack, taken on Apply. No station or buildable piece.

## Still open

- Is the dye system part of 1.0, or does it come after?
