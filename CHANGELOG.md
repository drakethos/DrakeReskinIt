# DrakesReskinIt

## Unreleased

- **Glow and Shine sliders** (model color popover): light an equipped weapon, tool, shield or armor in its color, and make it metallic and glossy. Kept on the item, shown to other players, saved in presets and share codes, cleared by Reset. Worn items only for now (not on the ground or on stands). Needs the next DrakeModsLibs (`GetModelFx` / `SetModelFx`).
- **Share a look:** *Copy code* puts the look in the preview on your clipboard as a short `RSK1:` code; *Paste code* imports one a friend sent as a preset. Icons and models that you or the server haven't unlocked are skipped when loaded, like any preset.
- **Favorites, Recent, Sort, Random:** star a look (the *Favorite* button, or right-click a tile) and it floats to the top with a star; the *Favorites* and *Recent* filters list your stars and your last 24 applied looks; a Sort menu (category, name, unlocked first); *Random* picks any unlocked look in view. Saved on this PC in `DrakesReskinIt.favorites.txt`.
- **Icon.** Same brass frame as the other mods: DrakeMods, rainbow Reskin, the portrait, leather to the red troll hide (skin and face stay as painted), and the two lines under them. Version stays 1.0.0-beta.2 until the next release.
- Plugin id is `com.drakemods.reskinit`, so the config file matches the suite. A character preview (an inventory mod's figure of you) wears the published look.

## 1.0.0-beta.2
- Beta. Requires **DrakeModsLibs 1.0.0-beta.1** or newer.
- **Packaging fix:** the zip now ships the DLL under `plugins/` so Gale and r2modman keep the folder layout (they flatten anything outside `plugins/`). A build guard (`check-gale-layout.py`) fails the release if that regresses. No code or gameplay change.

## 1.0.0-beta.1
- Beta. Requires **DrakeModsLibs 1.0.0-beta.1**.
- The look picker is in the new UI (`UkWindow`); the classic panel stays as a fallback.
- Colour buttons are rainbow swatches with a Color label; the colour dot is gone.

- Pinned to DrakeModsLibs 0.10.2.
- **Recolor skin-tight armor:** chest and leg armor drawn on the body (bear, wolf, troll leather, ...) now takes the model color too. Needs DrakeModsLibs 0.10.2.
- **Brightness slider** (x1.0 to x4.0) under the model color picker: lightens dark items toward white. Saved in presets.

## 0.1.0
- Release build. Pinned to DrakeModsLibs 0.10.0.
- Fix: the plugin crashed at startup on DrakeModsLibs 0.10.0 (`DrakeConfirmPanel` constructor), so the Reskin tab never appeared. The reset-confirm panel now calls the 0.10.0 constructor.

## 0.1.0-beta.1

First public beta: icon, model and color reskins with presets.

### Reskin your items
- **Reskin tab** in the shared inventory menu: Shift + right-click an item, pick **Reskin**. Crafting-style picker with search, a **Same type** filter (default), hover names, and a before/after preview.
- **New icon:** use any game item's icon. Shows in the inventory, hotbar, tooltips and pickup messages.
- **New model:** make an equipped weapon, tool, shield or armor piece look like another item of the same kind. Works in every slot, including weapons on your back, and other players see it.
- **Colors:** tint the icon and/or the equipped model with a color picker. Model colors are visible to other players.
- **Presets:** save a look (icon, model, colors) by name and load it onto any item. Stored on your PC, so they work on any character or server.
- **Apply / Reset:** apply everything in one go; Reset restores the original after a confirmation.

### For server admins
- Turn icon, model and color changes on or off separately (`EnableIcon`, `EnableModel`, `EnableColor`).
- Limit reskinning to admins and VIPs (`Access = AdminsAndVips`).
- Admin/VIP list and item exclusions can be your own or shared with DrakesRenameIt (`AdminSource`, `ExclusionSource`: Own / RenameIt / Merge).
- Unlocks: require that a look's item was seen or crafted first (`RequireDiscovery`), and lock looks from tiers the server hasn't reached (`ProgressionGate`, with `KeyAliases` and `ProgressionOverrides` for moderator keys). Locked looks show as silhouettes with the reason, or stay hidden (`ShowUndiscovered`).
- Optional cost per Apply (`CostEnabled`, `CostItem`, `CostAmount`).
- All settings sync from the server.

### Known limitations
- Dropped items and item / armor stands still show the original model.
- Models only swap between items of the same kind.

### Requirements
- DrakeModsLibs 0.9.11+, Jotunn 2.30.2+, BepInExPack Valheim 5.4.2351+. Everyone on a server needs the mod.
- Works alongside DrakesRenameIt: tabs are Rename, Paper, Reskin.
