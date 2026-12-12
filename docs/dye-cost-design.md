# Dyes: color costs materials (design draft)

Status: draft for discussion. Nothing here is built. Today a reskin costs one fixed item (`CostItem` x `CostAmount`) per Apply.

## Idea

A color is paid for in the materials that "make" it, by formula, instead of one flat item:
black costs coal, red costs raspberries, and so on. A server can leave it off, keep the flat cost, or switch to dyes.

## The formula (v1, simple on purpose)

1. Take the chosen tint (icon tint, model tint, or both) as RGB. A brightness boost above 1 counts as extra "pigment".
2. Split it into a small set of dye channels using fixed anchors (a table, server-editable):

   | Channel | Default item | Meaning |
   |---|---|---|
   | black | Coal | darkness: 1 minus the brightest channel |
   | white | (server picks; e.g. Feathers or Bone fragments) | lightness above mid grey |
   | red / yellow / blue | Raspberry / Cloudberries / Blueberries | the hue, split between the two nearest primaries |
   | green | Thistle (or yellow + blue) | optional direct channel |

3. Amount per channel = ceil(strength x `DyeUnitsPerFullTint`), where strength is how far the color is from "no tint" on that channel. White (no tint) costs nothing.
4. Boost above 1.0 and, later, glow add a surcharge item (for example Surtling Core for glow).
5. A cost is paid once per Apply, as now. Reset is free (nothing refunded, like today).

All item names are config, not code, so modded dyes and a modded world work.

## What has to change

- **ReskinCost** takes one item today. It needs a list of (item, amount) lines: `Describe` shows several lines, `TryPay` checks all and removes all or nothing. This is the main work, and RenameIt's `InventoryCost` has the same TODO, so it belongs in a shared Libs helper (minor Libs bump, one README line).
- **Config** (section `05 - Cost`): `CostMode = Flat | Dyes`, the channel table as `channel=Prefab` pairs, `DyeUnitsPerFullTint`, `GlowSurchargeItem`. All server-synced like the rest.
- **UI**: the cost line already exists in the picker; it grows to several lines (red when short). The color picker could show the running cost live as you drag.
- **Discovery tie-in (optional, nice)**: a color unlocks when the character has held that dye item, the same way looks unlock when you have held the item. Reuses the existing discovery code.

## Open questions for you

1. Do you want colors *gated* by dyes you have found (discovery), *priced* by dyes (cost), or both?
2. White: which vanilla item reads as white to players? There is no obvious one.
3. Should cheap, near-white tints be free, or is every tint charged?
4. Per-Apply cost, or per-color-change cost (so re-tweaking a color is free until you press Apply)?

## Testing plan

Unit-style hook tests for the formula (black costs coal only, red costs raspberries only, white costs nothing, a mix costs both), a window test that shows several cost lines, a pay-all-or-nothing test with one dye missing, and a `CostMode = Flat` test proving today's behavior is unchanged.
