using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DrakeModsLibs.API;
using DrakeModsLibs.Display;
using DrakeModsLibs.Progression;
using DrakesReskinIt.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace DrakesReskinIt.Testing;

/// <summary>DrakesTestLab finds methods marked with an attribute named <c>TestHookAttribute</c>. No reference to DrakesTestLab.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestHookAttribute : Attribute
{
    public TestHookAttribute(string name) => Name = name;
    public string Name { get; }
}

/// <summary>
/// Test hooks for automated ReskinIt tests: apply / reset through <see cref="ReskinApply"/> (the Reskin window's own rules) and read
/// the result. Item args: prefab (+ index); looks are item prefab names (icon, model); colors are #rrggbb.
/// </summary>
internal static class ReskinItTestHooks
{
    static Player P => Player.m_localPlayer ?? throw new InvalidOperationException("no local player");

    static string S(Dictionary<string, object?> a, string key, string fallback = "") =>
        a.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? fallback : fallback;

    static int I(Dictionary<string, object?> a, string key, int fallback = 0) =>
        a.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : fallback;

    static ItemDrop.ItemData Item(Dictionary<string, object?> a)
    {
        var prefab = S(a, "prefab");
        var list = P.GetInventory().GetAllItems()
            .Where(i => i?.m_shared != null && ((i.m_dropPrefab != null && i.m_dropPrefab.name.Equals(prefab, StringComparison.OrdinalIgnoreCase))
                                                || i.m_shared.m_name.Equals(prefab, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => i.m_gridPos.y).ThenBy(i => i.m_gridPos.x).ToList();
        var index = I(a, "index");
        if (list.Count <= index)
            throw new InvalidOperationException($"no inventory stack '{prefab}' (index {index})");
        return list[index];
    }

    static IconCatalogEntry? Entry(string prefab)
    {
        if (prefab.Length == 0)
            return null;
        var entry = IconCatalog.GetAll().FirstOrDefault(e => e.PrefabName.Equals(prefab, StringComparison.OrdinalIgnoreCase));
        if (entry != null)
            return entry;
        // The catalog lists each icon once: name the item that took this one (another item reusing the same sprite)
        var sprite = ObjectDB.instance?.GetItemPrefab(prefab)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_icons?.FirstOrDefault();
        var holder = sprite != null ? IconCatalog.GetAll().FirstOrDefault(e => e.Sprite == sprite) : null;
        string Flags(string name)
        {
            var go = ObjectDB.instance?.GetItemPrefab(name);
            bool jotunn;
            try { jotunn = Jotunn.Managers.ItemManager.Instance.GetItem(name) != null; } catch { jotunn = false; }
            return go == null ? "missing" : $"scene={(go.scene.IsValid() ? go.scene.name : "none")} jotunn={jotunn} index={ObjectDB.instance!.m_items.IndexOf(go)}";
        }
        throw new InvalidOperationException(holder != null
            ? $"'{prefab}' is not in the look catalog: its icon is listed under '{holder.PrefabName}' ({prefab}: {Flags(prefab)}; {holder.PrefabName}: {Flags(holder.PrefabName)})"
            : $"'{prefab}' is not in the look catalog");
    }

    static Color? Tint(string hex)
    {
        if (hex.Length == 0)
            return null;
        if (!ColorUtility.TryParseHtmlString(hex.StartsWith("#") ? hex : "#" + hex, out var c))
            throw new InvalidOperationException($"bad color '{hex}'");
        return c;
    }

    /// <summary>May the current player change it? kind = icon | model | color (ReskinIt's access + exclusions + Libs tag rules).</summary>
    [TestHook("reskin.can")]
    static bool Can(Dictionary<string, object?> args)
    {
        var item = Item(args);
        return S(args, "kind", "icon").ToLowerInvariant() switch
        {
            "icon" => CustomizeLibsAPI.CanReskinIcon(item, P),
            "model" => CustomizeLibsAPI.CanReskinModel(item, P),
            "color" or "colour" or "tint" => CustomizeLibsAPI.CanRecolor(item, P),
            var k => throw new InvalidOperationException($"kind must be icon, model or color (got '{k}')")
        };
    }

    /// <summary>Does the Reskin tab show for this item (any of icon / model / color allowed)?</summary>
    [TestHook("reskin.tabAvailable")]
    static bool TabAvailable(Dictionary<string, object?> args) =>
        AccessTools.Method(typeof(ReskinItPlugin), "IsReskinTabAvailable")?.Invoke(null, new object[] { Item(args) }) is true;

    /// <summary>
    /// Apply a look as the Reskin window does: icon / model = item prefab names, iconTint / modelTint = #rrggbb.
    /// Returns "" when applied, otherwise the message the player sees (nothing changes or is paid then).
    /// </summary>
    [TestHook("reskin.apply")]
    static string Apply(Dictionary<string, object?> args)
    {
        var iconTint = S(args, "iconTint");
        var modelTint = S(args, "modelTint");
        var fx = args.ContainsKey("glow") || args.ContainsKey("shine");
        return ReskinApply.TryApply(Item(args), P, Entry(S(args, "icon")), Entry(S(args, "model")),
            iconTint.Length > 0, Tint(iconTint), modelTint.Length > 0, Tint(modelTint), fx, I(args, "glow"), I(args, "shine")) ?? "";
    }

    [TestHook("reskin.reset")]
    static bool Reset(Dictionary<string, object?> args)
    {
        ReskinApply.Reset(Item(args), P);
        return true;
    }

    /// <summary>The icon override's source item (prefab), "" when original.</summary>
    [TestHook("reskin.icon")]
    static string Icon(Dictionary<string, object?> args) => CustomizeLibsAPI.GetIconOverride(Item(args)) ?? "";

    [TestHook("reskin.model")]
    static string Model(Dictionary<string, object?> args) => CustomizeLibsAPI.GetModelOverride(Item(args)) ?? "";

    [TestHook("reskin.iconTint")]
    static string IconTint(Dictionary<string, object?> args) =>
        CustomizeLibsAPI.GetIconTint(Item(args)) is { } c ? "#" + ColorUtility.ToHtmlStringRGB(c) : "";

    /// <summary>The stored glow and shine steps: "glow,shine".</summary>
    [TestHook("reskin.fx")]
    static string Fx(Dictionary<string, object?> args)
    {
        CustomizeLibsAPI.GetModelFx(Item(args), out var g, out var sh);
        return g + "," + sh;
    }

    /// <summary>Is the worn model really lit? "glow=N shine=M" read back from the renderers' property blocks
    /// (emission peak scaled to steps of 0..15, metallic to steps), "none" when the model carries no look.</summary>
    [TestHook("reskin.wornFx")]
    static string WornFx(Dictionary<string, object?> args)
    {
        var vis = P.GetComponent<VisEquipment>() ?? throw new InvalidOperationException("no VisEquipment");
        var slot = S(args, "slot", "right").ToLowerInvariant();
        var instance = slot switch { "right" => "m_rightItemInstance", "left" => "m_leftItemInstance", "helmet" => "m_helmetItemInstance", _ => throw new InvalidOperationException("slot") };
        if (AccessTools.Field(typeof(VisEquipment), instance)?.GetValue(vis) is not GameObject go || go == null)
            return "nothing worn";
        var block = new MaterialPropertyBlock();
        float glow = 0, lift = 0;
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            r.GetPropertyBlock(block);
            var m = r.sharedMaterial;
            if (block.isEmpty || m == null)
                continue;
            if (m.HasProperty("_EmissionColor")) { var e = block.GetColor("_EmissionColor"); glow = Mathf.Max(glow, e.r, e.g, e.b); }
            if (m.HasProperty("_Metallic")) lift = Mathf.Max(lift, block.GetFloat("_Metallic") - m.GetFloat("_Metallic"));
        }

        return $"glow={Mathf.RoundToInt(glow / 3f * 15f)} shine={Mathf.Max(0f, lift).ToString("0.00", CultureInfo.InvariantCulture)}";
    }

    [TestHook("reskin.modelTint")]
    static string ModelTint(Dictionary<string, object?> args) =>
        CustomizeLibsAPI.GetModelTint(Item(args)) is { } c ? "#" + ColorUtility.ToHtmlStringRGB(c) : "";

    /// <summary>Why a look is locked for the current player ("" = available): look = item prefab.</summary>
    [TestHook("reskin.lockReason")]
    static string LockReason(Dictionary<string, object?> args) =>
        ReskinUnlocks.LockReason(Entry(S(args, "look")) ?? throw new InvalidOperationException("needs look"), ReskinUnlocks.Begin(P)) ?? "";

    /// <summary>Would this look fit the item as a model (same kind of equippable)?</summary>
    [TestHook("reskin.modelFits")]
    static bool ModelFits(Dictionary<string, object?> args) => ItemLookService.IsModelCompatible(Item(args), Entry(S(args, "look")));

    // ---------- the Reskin window (UI Toolkit look picker)

    static ToolkitLookPicker Window()
    {
        var panel = AccessTools.Field(typeof(ReskinItPlugin), "Picker")?.GetValue(null)
                    ?? throw new InvalidOperationException("no look picker");
        return AccessTools.Field(panel.GetType(), "_toolkit")?.GetValue(panel) as ToolkitLookPicker
               ?? throw new InvalidOperationException("the new-look Reskin window has not been built (UseToolkitUi off, or never opened)");
    }

    static T F<T>(object o, string name) => (T)AccessTools.Field(o.GetType(), name).GetValue(o)!;

    static System.Collections.IList Cells() => F<System.Collections.IList>(Window(), "_cells");

    static (VisualElement Root, IconCatalogEntry? Entry, string? Lock, bool Shown) CellInfo(object cell)
    {
        var root = F<VisualElement>(cell, "Root");
        var entry = F<IconCatalogEntry?>(cell, "Entry");
        var lockReason = F<string?>(cell, "Lock");
        return (root, entry, lockReason, entry != null && root.resolvedStyle.display != DisplayStyle.None);
    }

    /// <summary>Open the item's Reskin tab directly (fallback; tests normally Shift+right-click and click the Reskin tab).</summary>
    [TestHook("reskin.open")]
    static bool Open(Dictionary<string, object?> args) =>
        DrakeModsLibs.UI.DrakeTabHost.OpenForItem(Item(args), ReskinItPlugin.TabId);

    [TestHook("reskin.windowOpen")]
    static bool WindowOpen()
    {
        var panel = AccessTools.Field(typeof(ReskinItPlugin), "Picker")?.GetValue(null);
        return panel != null && AccessTools.Property(panel.GetType(), "IsOpen")?.GetValue(panel) is true;
    }

    /// <summary>What the grid shows: "visible=N unlocked=M mode=Both filter=Same type".</summary>
    [TestHook("reskin.grid")]
    static string Grid()
    {
        var w = Window();
        return $"visible={F<int>(w, "_visibleCount")} unlocked={F<int>(w, "_unlockedCount")} mode={F<object>(w, "_mode")} filter={F<string>(w, "_filter")}";
    }

    /// <summary>One look in the grid: "unlocked", "locked: reason" (shown dark) or "absent" (not shown).</summary>
    [TestHook("reskin.cell")]
    static string Cell(Dictionary<string, object?> args)
    {
        var look = S(args, "look");
        foreach (var c in Cells())
        {
            var info = CellInfo(c);
            if (info.Shown && info.Entry!.PrefabName.Equals(look, StringComparison.OrdinalIgnoreCase))
                return info.Lock == null ? "unlocked" : "locked: " + info.Lock;
        }

        return "absent";
    }

    /// <summary>Categories of the looks the grid shows, comma separated.</summary>
    [TestHook("reskin.gridCategories")]
    static string GridCategories() =>
        string.Join(",", Cells().Cast<object>().Select(CellInfo).Where(i => i.Shown).Select(i => i.Entry!.Category.ToString()).Distinct().OrderBy(s => s));

    /// <summary>Click a look in the grid (a real click event on its cell; locked cells just show their reason). False when it is not shown.</summary>
    [TestHook("reskin.pick")]
    static bool Pick(Dictionary<string, object?> args)
    {
        var look = S(args, "look");
        foreach (var c in Cells())
        {
            var info = CellInfo(c);
            if (!info.Shown || !info.Entry!.PrefabName.Equals(look, StringComparison.OrdinalIgnoreCase))
                continue;
            using (var click = ClickEvent.GetPooled())
            {
                click.target = info.Root;
                info.Root.SendEvent(click);
            }

            return true;
        }

        return false;
    }

    /// <summary>What is picked but not applied yet: "icon=X model=Y iconTint=#.. modelTint=#..".</summary>
    [TestHook("reskin.pending")]
    static string Pending()
    {
        var w = Window();
        string Hex(object? c) => c is Color col ? "#" + ColorUtility.ToHtmlStringRGB(col) : "";
        return $"icon={F<IconCatalogEntry?>(w, "_pendingIcon")?.PrefabName} model={F<IconCatalogEntry?>(w, "_pendingModel")?.PrefabName} " +
               $"iconTint={(F<bool>(w, "_iconTintDirty") ? Hex(AccessTools.Field(w.GetType(), "_pendingIconTint").GetValue(w)) : "")} " +
               $"modelTint={(F<bool>(w, "_modelTintDirty") ? Hex(AccessTools.Field(w.GetType(), "_pendingModelTint").GetValue(w)) : "")}";
    }

    /// <summary>The window's mode switch: icon, model or both (the segmented control).</summary>
    [TestHook("reskin.setMode")]
    static bool SetMode(Dictionary<string, object?> args)
    {
        var w = Window();
        var mode = AccessTools.Field(w.GetType(), "_mode").FieldType;
        var value = Enum.Parse(mode, S(args, "mode", "Both"), true);
        AccessTools.Method(w.GetType(), "SetMode").Invoke(w, new[] { value });
        return true;
    }

    /// <summary>The window's filter buttons: "All", "Same type" or a category name.</summary>
    [TestHook("reskin.setFilter")]
    static bool SetFilter(Dictionary<string, object?> args)
    {
        AccessTools.Method(typeof(ToolkitLookPicker), "SetFilter").Invoke(Window(), new object[] { S(args, "filter", "All") });
        return true;
    }

    /// <summary>Pick a colour as the colour picker does: model = true for the model colour, hex = #rrggbb.</summary>
    [TestHook("reskin.pickColor")]
    static bool PickColor(Dictionary<string, object?> args)
    {
        var w = Window();
        var model = string.Equals(S(args, "target", "icon"), "model", StringComparison.OrdinalIgnoreCase);
        AccessTools.Method(w.GetType(), "OpenColor").Invoke(w, new object[] { model });
        var picker = F<object>(w, "_colorPicker");
        if (AccessTools.Property(picker.GetType(), "Picked")?.GetValue(picker) is not Action<string> picked)
            picked = AccessTools.Field(picker.GetType(), "Picked")?.GetValue(picker) as Action<string> ?? throw new InvalidOperationException("colour picker has no Picked handler");
        picked(S(args, "hex"));
        return true;
    }

    /// <summary>Load a saved preset by name (the presets dropdown).</summary>
    [TestHook("reskin.loadPreset")]
    static bool LoadPreset(Dictionary<string, object?> args)
    {
        var name = S(args, "preset");
        var list = ReskinPresets.All;
        for (var i = 0; i < list.Count; i++)
        {
            if (!list[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            AccessTools.Method(typeof(ToolkitLookPicker), "LoadPreset").Invoke(Window(), new object[] { i + 1 });
            return true;
        }

        return false;
    }

    [TestHook("reskin.presets")]
    static string Presets() => string.Join(", ", ReskinPresets.All.Select(p => p.Name));

    /// <summary>Share code for a look (args icon, model, iconTint hex, name); what Copy code puts on the clipboard.</summary>
    [TestHook("reskin.encodeCode")]
    static string EncodeCode(Dictionary<string, object?> args) => ReskinPresets.Encode(new ReskinPreset
    {
        Name = S(args, "title", "Shared"),
        IconRef = S(args, "icon", ""),
        ModelRef = S(args, "model", ""),
        IconTint = ItemLookService.ParseColor(S(args, "iconTint", "")),
    });

    /// <summary>Read a share code: "name|icon|model|iconTint", or "invalid".</summary>
    [TestHook("reskin.decodeCode")]
    static string DecodeCode(Dictionary<string, object?> args) =>
        ReskinPresets.TryDecode(S(args, "code", ""), out var p)
            ? $"{p.Name}|{p.IconRef}|{p.ModelRef}|{ItemLookService.FormatColor(p.IconTint)}"
            : "invalid";

    /// <summary>Encode then decode a look: "name|icon|model|iconTint" as it comes back, or "invalid".</summary>
    [TestHook("reskin.roundTrip")]
    static string RoundTrip(Dictionary<string, object?> args) =>
        DecodeCode(new Dictionary<string, object?> { ["code"] = EncodeCode(args) });

    /// <summary>The Glow and Shine sliders in the window.</summary>
    [TestHook("reskin.setFx")]
    static bool SetFxHook(Dictionary<string, object?> args)
    {
        AccessTools.Method(typeof(ToolkitLookPicker), "SetFx").Invoke(Window(), new object[] { I(args, "glow"), I(args, "shine") });
        return true;
    }

    /// <summary>Encode then decode: "title|glow|shine".</summary>
    [TestHook("reskin.roundTripFx")]
    static string RoundTripFx(Dictionary<string, object?> args) =>
        ReskinPresets.TryDecode(ReskinPresets.Encode(new ReskinPreset { Name = S(args, "title", "Fx"), IconRef = S(args, "icon", ""), Glow = I(args, "glow"), Shine = I(args, "shine") }), out var p)
            ? $"{p.Name}|{p.Glow}|{p.Shine}" : "invalid";

    /// <summary>Star or unstar the look currently picked in the window (the Favorite button).</summary>
    [TestHook("reskin.toggleFavorite")]
    static bool ToggleFavoriteHook()
    {
        AccessTools.Method(typeof(ToolkitLookPicker), "ToggleFavorite").Invoke(Window(), null);
        return true;
    }

    /// <summary>The Random button.</summary>
    [TestHook("reskin.random")]
    static bool RandomHook()
    {
        AccessTools.Method(typeof(ToolkitLookPicker), "PickRandom").Invoke(Window(), null);
        return true;
    }

    /// <summary>First look shown in the grid (after sorting and starring).</summary>
    [TestHook("reskin.firstCell")]
    static string FirstCell() =>
        Cells().Cast<object>().Select(CellInfo).Where(i => i.Shown).Select(i => i.Entry!.PrefabName).FirstOrDefault() ?? "";

    /// <summary>What the Copy code button put on the clipboard.</summary>
    [TestHook("reskin.clipboard")]
    static string Clipboard() => GUIUtility.systemCopyBuffer ?? "";

    /// <summary>Put text on the clipboard (what a friend's code looks like before Paste code).</summary>
    [TestHook("reskin.setClipboard")]
    static bool SetClipboard(Dictionary<string, object?> args)
    {
        GUIUtility.systemCopyBuffer = S(args, "text", "");
        return true;
    }

    /// <summary>Choose the Sort menu entry: 0 category, 1 name, 2 unlocked first.</summary>
    [TestHook("reskin.setSort")]
    static bool SetSort(Dictionary<string, object?> args)
    {
        var w = Window();
        AccessTools.Field(typeof(ToolkitLookPicker), "_sortMode").SetValue(w, int.Parse(S(args, "mode", "0"), CultureInfo.InvariantCulture));
        AccessTools.Method(typeof(ToolkitLookPicker), "RefreshGrid").Invoke(w, null);
        return true;
    }

    [TestHook("reskin.clearFavorites")]
    static bool ClearFavorites()
    {
        ReskinFavorites.ClearRecent();
        foreach (var e in CustomizeLibsAPI.GetIconCatalog())
            if (ReskinFavorites.IsFavorite(e.SourceRef))
                ReskinFavorites.Toggle(e.SourceRef);
        return true;
    }

    [TestHook("reskin.deletePresetFile")]
    static bool DeletePresets()
    {
        foreach (var p in ReskinPresets.All.ToList())
            ReskinPresets.Delete(p.Name);
        return true;
    }

    // ---------- what is really drawn

    static readonly string[] HashFields = { "m_currentRightItemHash", "m_currentLeftItemHash", "m_currentHelmetItemHash", "m_currentChestItemHash", "m_currentLegItemHash", "m_currentShoulderItemHash" };

    /// <summary>The model the character really wears in a slot (right, left, helmet, chest, legs, shoulder): its item prefab name.</summary>
    [TestHook("reskin.wornModel")]
    static string WornModel(Dictionary<string, object?> args)
    {
        var vis = P.GetComponent<VisEquipment>() ?? throw new InvalidOperationException("no VisEquipment");
        var slot = S(args, "slot", "right").ToLowerInvariant();
        var field = slot switch
        {
            "right" => "m_currentRightItemHash", "left" => "m_currentLeftItemHash", "helmet" => "m_currentHelmetItemHash",
            "chest" => "m_currentChestItemHash", "legs" => "m_currentLegItemHash", "shoulder" => "m_currentShoulderItemHash",
            _ => throw new InvalidOperationException($"unknown slot '{slot}'")
        };
        var hash = AccessTools.Field(typeof(VisEquipment), field)?.GetValue(vis) is int h ? h : 0;
        if (hash == 0)
            return "";
        var prefab = ObjectDB.instance.GetItemPrefab(hash);
        return prefab != null ? prefab.name : hash.ToString();
    }

    /// <summary>
    /// The model a character PREVIEW wears: the figure an inventory mod draws of you (a clone of the player with no network identity).
    /// "figures=N;chest=ArmorBronzeChest;..." for the slots asked (comma separated "slots", default all); figures=0 when no mod draws one.
    /// </summary>
    [TestHook("reskin.previewWorn")]
    static string PreviewWorn(Dictionary<string, object?> args)
    {
        var fields = new Dictionary<string, string>
        {
            ["right"] = "m_currentRightItemHash", ["left"] = "m_currentLeftItemHash", ["helmet"] = "m_currentHelmetItemHash",
            ["chest"] = "m_currentChestItemHash", ["legs"] = "m_currentLegItemHash", ["shoulder"] = "m_currentShoulderItemHash"
        };
        var wanted = S(args, "slots", string.Join(",", fields.Keys)).Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => fields.ContainsKey(x)).ToList();
        VisEquipment? figure = null;
        var count = 0;
        foreach (var vis in Resources.FindObjectsOfTypeAll<VisEquipment>())
        {
            if (vis == null || !vis.gameObject.activeInHierarchy || vis == P.GetComponent<VisEquipment>())
                continue;
            var owner = vis.GetComponentInParent<Player>();
            if (owner == null || owner == P)
                continue;
            var view = owner.GetComponent<ZNetView>();
            if (view != null && view.IsValid())
                continue; // a real other player
            count++;
            figure ??= vis;
        }

        if (figure == null)
            return "figures=0";
        var nv = AccessTools.Field(typeof(VisEquipment), "m_nview")?.GetValue(figure) as ZNetView;
        var parts = new List<string>
        {
            "figures=" + count, "nview=" + (nv == null ? "null" : nv.IsValid() ? "valid" : "invalid"),
            "helmetItem=" + (AccessTools.Field(typeof(VisEquipment), "m_helmetItem")?.GetValue(figure) as string ?? ""),
            "enabled=" + ((Behaviour)figure).enabled
        };
        foreach (var slot in wanted)
        {
            var hash = AccessTools.Field(typeof(VisEquipment), fields[slot])?.GetValue(figure) is int h ? h : 0;
            var prefab = hash == 0 ? null : ObjectDB.instance.GetItemPrefab(hash);
            parts.Add(slot + "=" + (hash == 0 ? "" : prefab != null ? prefab.name : hash.ToString()));
        }

        return string.Join(";", parts);
    }

    /// <summary>Diagnostic: what Libs resolves for the preview figure: "isPreview=..;zdo=..;models=..;localZdo=.."</summary>
    [TestHook("reskin.previewLibs")]
    static string PreviewLibs(Dictionary<string, object?> args)
    {
        try
        {
            return PreviewLibsCore();
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException ?? ex;
            return "error: " + inner.GetType().Name + ": " + inner.Message + " @ " + (inner.StackTrace ?? "").Split((char)10).FirstOrDefault();
        }
    }

    static string PreviewLibsCore()
    {
        var patches = AccessTools.TypeByName("DrakeModsLibs.Patches.ItemLookPatches") ?? throw new InvalidOperationException("no ItemLookPatches");
        var isPreview = AccessTools.Method(patches, "IsLocalPreview");
        var zdoOf = AccessTools.Method(patches, "ZdoOf");
        var signature = AccessTools.Method(patches, "LookSignature");
        if (isPreview == null || zdoOf == null)
            return "libs-without-preview-fix";
        var me = P.GetComponent<VisEquipment>();
        var meZdo = zdoOf.Invoke(null, new object?[] { me }) as ZDO;
        var lines = new List<string> { "localZdo=" + (meZdo != null) + ";localSig=" + (meZdo != null && signature != null ? signature.Invoke(null, new object?[] { meZdo }) : "-") };
        foreach (var vis in Resources.FindObjectsOfTypeAll<VisEquipment>())
        {
            if (vis == null || vis == me || !vis.gameObject.activeInHierarchy)
                continue;
            var preview = isPreview.Invoke(null, new object?[] { vis }) is true;
            var zdo = zdoOf.Invoke(null, new object?[] { vis }) as ZDO;
            lines.Add($"{vis.transform.root.name}/{vis.name}:preview={preview},zdo={(zdo != null ? "yes" : "no")}");
        }

        return string.Join(" | ", lines.Take(6));
    }

    /// <summary>SPIKE (glow / metallic / shine): what the worn model's shaders offer, and whether a property block can drive them.
    /// args slot (right|left|helmet), apply (true to set emission, metallic and smoothness through a property block).
    /// Returns one line per distinct shader: "shader | _EmissionColor _Metallic _Glossiness _Smoothness | _EMISSION keyword | readback".</summary>
    [TestHook("reskin.fxProbe")]
    static string FxProbe(Dictionary<string, object?> args)
    {
        var vis = P.GetComponent<VisEquipment>() ?? throw new InvalidOperationException("no VisEquipment");
        var slot = S(args, "slot", "right").ToLowerInvariant();
        var instance = slot switch { "right" => "m_rightItemInstance", "left" => "m_leftItemInstance", "helmet" => "m_helmetItemInstance", _ => throw new InvalidOperationException("slot") };
        if (AccessTools.Field(typeof(VisEquipment), instance)?.GetValue(vis) is not GameObject go || go == null)
            return "nothing worn";
        var apply = S(args, "apply", "false") == "True" || S(args, "apply", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
        var ids = new[] { "_EmissionColor", "_Metallic", "_Glossiness", "_Smoothness" }.Select(Shader.PropertyToID).ToArray();
        var seen = new HashSet<string>();
        var lines = new List<string>();
        var block = new MaterialPropertyBlock();
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            var m = r.sharedMaterial;
            if (m == null || !seen.Add(m.shader.name))
                continue;
            var has = string.Join(" ", new[] { "_EmissionColor", "_Metallic", "_Glossiness", "_Smoothness" }.Select(n => n + "=" + (m.HasProperty(n) ? "Y" : "n")));
            var line = $"{m.shader.name} | {has} | _EMISSION={(m.IsKeywordEnabled("_EMISSION") ? "on" : "off")}";
            if (apply)
            {
                r.GetPropertyBlock(block);
                block.SetColor(ids[0], new Color(3f, 1.2f, 0.2f, 1f));
                block.SetFloat(ids[1], 1f);
                block.SetFloat(ids[2], 1f);
                block.SetFloat(ids[3], 1f);
                r.SetPropertyBlock(block);
                r.GetPropertyBlock(block);
                line += $" | readback emission={block.GetColor(ids[0])} metallic={block.GetFloat(ids[1])}";
            }
            lines.Add(line);
        }

        return string.Join("\n", lines);
    }

    /// <summary>The colour the worn model in a slot is drawn with (renderer _Color), "" when not tinted.</summary>
    [TestHook("reskin.wornTint")]
    static string WornTint(Dictionary<string, object?> args)
    {
        var vis = P.GetComponent<VisEquipment>() ?? throw new InvalidOperationException("no VisEquipment");
        var slot = S(args, "slot", "right").ToLowerInvariant();
        var instance = slot switch
        {
            "right" => "m_rightItemInstance", "left" => "m_leftItemInstance", "helmet" => "m_helmetItemInstance",
            _ => throw new InvalidOperationException("wornTint supports right, left, helmet")
        };
        if (AccessTools.Field(typeof(VisEquipment), instance)?.GetValue(vis) is not GameObject go || go == null)
            return "";
        var block = new MaterialPropertyBlock();
        var id = Shader.PropertyToID("_Color");
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            r.GetPropertyBlock(block);
            if (block.isEmpty)
                continue;
            var c = block.GetColor(id);
            if (c != Color.white && c != default)
                return "#" + ColorUtility.ToHtmlStringRGB(c);
        }

        return "";
    }

    /// <summary>The icon the inventory shows for the stack: "sprite=<name> color=#rrggbb" (opens the inventory to draw it).</summary>
    [TestHook("reskin.iconShown")]
    static string IconShown(Dictionary<string, object?> args)
    {
        var item = Item(args);
        var gui = InventoryGui.instance ?? throw new InvalidOperationException("no inventory window");
        if (!InventoryGui.IsVisible())
            gui.Show(null);
        var grid = gui.m_playerGrid;
        // redraw the grid the way the inventory window does every frame
        var update = AccessTools.Method(typeof(InventoryGrid), "UpdateInventory", new[] { typeof(Inventory), typeof(Player), typeof(ItemDrop.ItemData) });
        if (update != null)
            update.Invoke(grid, new object?[] { P.GetInventory(), P, null });
        else
            AccessTools.Method(typeof(InventoryGrid), "UpdateGui", new[] { typeof(Player), typeof(ItemDrop.ItemData) })?.Invoke(grid, new object?[] { P, null });
        if (AccessTools.Field(typeof(InventoryGrid), "m_elements")?.GetValue(grid) is not System.Collections.IList elements)
            throw new InvalidOperationException("inventory grid elements not found");
        if (elements.Count == 0)
            return "none: the grid has no slots";
        // Field names differ between game builds: take the element's Vector2i (its slot) and its Image named like "icon"
        var type = elements[0]!.GetType();
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var posField = type.GetFields(all).FirstOrDefault(f => f.FieldType == typeof(Vector2i));
        var iconField = type.GetFields(all).FirstOrDefault(f => f.FieldType == typeof(UnityEngine.UI.Image) && f.Name.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0)
                        ?? type.GetFields(all).FirstOrDefault(f => f.FieldType == typeof(UnityEngine.UI.Image));
        if (posField == null || iconField == null)
            return "none: slot fields not found (" + string.Join(", ", type.GetFields(all).Select(f => f.Name + ":" + f.FieldType.Name)) + ")";
        foreach (var e in elements)
        {
            if (posField.GetValue(e) is not Vector2i pos || pos.x != item.m_gridPos.x || pos.y != item.m_gridPos.y)
                continue;
            if (iconField.GetValue(e) is not UnityEngine.UI.Image image || image == null)
                return "none: the slot has no icon image";
            return $"sprite={(image.sprite != null ? image.sprite.name : "")} color=#{ColorUtility.ToHtmlStringRGB(image.color)}";
        }

        return $"none: no slot at {item.m_gridPos.x},{item.m_gridPos.y} among {elements.Count} slots";
    }

    /// <summary>
    /// Forget that this character crafted an item (RequireDiscovery Crafted keeps the list in the character file, so a craft in an
    /// earlier test or run still counts): prefab, or "" for all. Returns how many entries are left.
    /// </summary>
    [TestHook("reskin.forgetCrafted")]
    static int ForgetCrafted(Dictionary<string, object?> args)
    {
        P.m_customData.TryGetValue(DrakeDiscovery.CraftedKey, out var raw);
        var prefab = S(args, "prefab");
        var left = (raw ?? "").Split(',').Where(x => x.Length > 0 && prefab.Length > 0 && !x.Equals(prefab, StringComparison.Ordinal)).ToList();
        P.m_customData[DrakeDiscovery.CraftedKey] = string.Join(",", left);
        return left.Count;
    }

    /// <summary>
    /// Every shown UI image outside the HUD hotbar that draws the icon of <c>look</c> (an item prefab), with the colour it is drawn in:
    /// "n=2;#FF0000@path | #FFFFFF@path". Reads any mod's slot UI (equipment panels, extra slots, replacement inventories), not just the vanilla grid.
    /// </summary>
    [TestHook("reskin.slotIcons")]
    static string SlotIcons(Dictionary<string, object?> args)
    {
        var icon = PrefabIcon(args);
        var found = new List<string>();
        foreach (var img in Resources.FindObjectsOfTypeAll<UnityEngine.UI.Image>())
        {
            if (img == null || img.sprite == null || img.sprite.name != icon || !img.enabled || !img.gameObject.activeInHierarchy || img.canvas == null)
                continue;
            var path = img.name;
            for (var t = img.transform.parent; t != null && path.Length < 110; t = t.parent)
                path = t.name + "/" + path;
            if (path.IndexOf("HotKeyBar", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf("MessageIcon", StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            found.Add($"#{ColorUtility.ToHtmlStringRGB(img.color)}@{path}");
        }

        return $"n={found.Count};" + string.Join(" | ", found.Take(8));
    }

    /// <summary>Is the icon the game reports for the stack (ItemData.GetIcon) the icon of <c>look</c> (an item prefab)?</summary>
    [TestHook("reskin.itemIconIs")]
    static bool ItemIconIs(Dictionary<string, object?> args) => (Item(args).GetIcon()?.name ?? "") == PrefabIcon(args);

    /// <summary>What the Reskin window's preview shows: "big=sprite/#rrggbb;iconWas=..;iconNow=..;modelWas=..;modelNow=..".</summary>
    [TestHook("reskin.previewShows")]
    static string PreviewShows(Dictionary<string, object?> args)
    {
        var w = Window();
        string Show(string field)
        {
            var ve = F<VisualElement>(w, field);
            var image = ve.childCount > 0 && ve[0].pickingMode == PickingMode.Ignore ? ve[0] : ve;
            var sprite = image.style.backgroundImage.value.sprite;
            var tint = image.style.unityBackgroundImageTintColor.value;
            return $"{(sprite != null ? sprite.name : "none")}/#{ColorUtility.ToHtmlStringRGB(tint)}";
        }

        return $"big={Show("_bigIcon")};iconWas={Show("_iconWas")};iconNow={Show("_iconNow")};modelWas={Show("_modelWas")};modelNow={Show("_modelNow")}";
    }

    /// <summary>The icon the game itself reports for the stack (ItemData.GetIcon, which other UIs use too).</summary>
    [TestHook("reskin.itemIcon")]
    static string ItemIcon(Dictionary<string, object?> args) => Item(args).GetIcon() is { } s ? s.name : "";

    /// <summary>Does the inventory slot of the stack show the icon of <c>look</c> (an item prefab)?</summary>
    [TestHook("reskin.iconIs")]
    static bool IconIs(Dictionary<string, object?> args) =>
        IconShown(args).StartsWith("sprite=" + PrefabIcon(args) + " ", StringComparison.Ordinal);

    /// <summary>Wear the stack (as clicking it in the inventory does).</summary>
    [TestHook("reskin.equip")]
    static bool Equip(Dictionary<string, object?> args)
    {
        var item = Item(args);
        return P.IsItemEquiped(item) || P.EquipItem(item, true);
    }

    /// <summary>Sprite name of an item prefab's own icon (to compare with iconShown).</summary>
    [TestHook("reskin.prefabIcon")]
    static string PrefabIcon(Dictionary<string, object?> args)
    {
        var go = ObjectDB.instance.GetItemPrefab(S(args, "look")) ?? throw new InvalidOperationException("unknown item");
        var icons = go.GetComponent<ItemDrop>().m_itemData.m_shared.m_icons;
        return icons != null && icons.Length > 0 && icons[0] != null ? icons[0].name : "";
    }

    /// <summary>The pigment bill for a hypothetical apply: "Coal:4,Raspberry:2" ("" = free). args prefab (the item, for its size),
    /// iconTint / modelTint = #rrggbb, glow, shine.</summary>
    [TestHook("reskin.pigments")]
    static string Pigments(Dictionary<string, object?> args) =>
        string.Join(",", PigmentCost.Compute(RequestFrom(args)).Select(l => $"{l.Prefab}:{l.Amount}"));

    /// <summary>The cost line the window would show for that apply.</summary>
    [TestHook("reskin.costFor")]
    static string CostFor(Dictionary<string, object?> args) => ReskinCost.Describe(P, RequestFrom(args));

    static CostRequest RequestFrom(Dictionary<string, object?> args) => new CostRequest
    {
        Item = Item(args),
        IconTint = Tint(S(args, "iconTint")),
        ModelTint = Tint(S(args, "modelTint")),
        Glow = I(args, "glow"),
        Shine = I(args, "shine"),
    };

    /// <summary>Close the color popover and the presets list (a click elsewhere).</summary>
    [TestHook("reskin.closePopovers")]
    static bool ClosePopoversHook()
    {
        AccessTools.Method(typeof(ToolkitLookPicker), "ClosePopovers").Invoke(Window(), null);
        return true;
    }

    /// <summary>The cost line as the open window shows it right now.</summary>
    /// <summary>The cost chips the window draws: "Raspberry x4 have 2 short; Coal x4 have 6 ok" ("" = free).</summary>
    [TestHook("reskin.costChips")]
    static string CostChips() =>
        string.Join("; ", ((System.Collections.Generic.List<ReskinCost.Chip>)AccessTools.Field(typeof(ToolkitLookPicker), "_costChips").GetValue(Window()))
            .Select(c => $"{c.Name} x{c.Amount} have {c.Have} {(c.NotFound ? "notfound" : c.Short ? "short" : "ok")}{(c.Icon != null ? " icon" : " noicon")}"));

    [TestHook("reskin.windowCost")]
    static string WindowCost() =>
        (AccessTools.Field(typeof(ToolkitLookPicker), "_cost").GetValue(Window()) as UnityEngine.UIElements.Label)?.text ?? "";

    [TestHook("reskin.elevated")]
    static bool Elevated() => ReskinItConfig.Permissions.IsElevated(P);

    /// <summary>The cost line the window shows ("" when free).</summary>
    [TestHook("reskin.costLine")]
    static string CostLine() => ReskinCost.Describe(P);
}
