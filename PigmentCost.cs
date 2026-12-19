using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DrakeModsLibs.Display;
using UnityEngine;

namespace DrakesReskinIt;

/// <summary>What the player is about to pay for: only the parts they changed (a cleared color costs nothing).</summary>
internal sealed class CostRequest
{
    public ItemDrop.ItemData? Item;
    public Color? IconTint, ModelTint;
    public int Glow, Shine;
}

/// <summary>One line of a pigment bill: an item (resolved from the game's item data) and how many.</summary>
internal readonly struct CostLine
{
    public readonly string Prefab, SharedName, DisplayName;
    public readonly int Amount;
    public readonly Sprite? Icon;

    public CostLine(string prefab, string sharedName, string displayName, int amount, Sprite? icon = null)
    {
        Icon = icon;
        Prefab = prefab;
        SharedName = sharedName;
        DisplayName = displayName;
        Amount = amount;
    }
}

/// <summary>
/// Turns a color (and glow / shine steps) into a bill of pigment items. A color is split into channels
/// (black, gray, white, red, yellow, green, cyan, blue); each channel's strength 0..1 falls into a band
/// (<c>upper:amount</c>, config) that gives a whole number of items. Items come from config by prefab name.
/// </summary>
internal static class PigmentCost
{
    public static readonly string[] Channels = { "black", "gray", "white", "red", "yellow", "green", "cyan", "blue" };

    const string DefaultTable = "black=Coal,gray=Stone,white=Feathers,red=Raspberry,yellow=Dandelion,green=NeckTail,cyan=GreydwarfEye,blue=Blueberries";
    public const string DefaultBands = "0.15:0,0.40:1,0.70:2,1.00:4";
    public const string DefaultFxBands = "0:0,5:1,10:2,15:4";

    // Hue wheel in 60 degree steps: red, yellow, green, cyan, blue, magenta (red + blue).
    static readonly string[] Wheel = { "red", "yellow", "green", "cyan", "blue", "magenta" };

    static readonly HashSet<string> Warned = new();

    /// <summary>The whole bill for a request, items merged. Empty when nothing needs paying.</summary>
    public static List<CostLine> Compute(CostRequest? request)
    {
        var amounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // prefab -> amount
        if (request == null)
            return new List<CostLine>();

        var table = ParseTable(ReskinItConfig.DyePigments);
        var bands = ParseBands(ReskinItConfig.DyeBands, DefaultBands);
        var sizeMult = SizeMultiplier(request.Item);
        var scale = ReskinItConfig.DyeCostScale;

        void AddColor(Color? tint, float multiplier)
        {
            if (tint == null)
                return;
            foreach (var kv in Strengths(tint.Value))
            {
                if (!table.TryGetValue(kv.Key, out var prefab))
                    continue;
                var band = Band(bands, kv.Value);
                if (band <= 0)
                    continue;
                var n = Mathf.Max(1, Mathf.CeilToInt(band * multiplier * scale));
                if (scale > 0f)
                    amounts[prefab] = amounts.TryGetValue(prefab, out var have) ? have + n : n;
            }
        }

        AddColor(request.IconTint, 1f);
        AddColor(request.ModelTint, sizeMult);

        var fxBands = ParseBands(ReskinItConfig.FxBands, DefaultFxBands);
        AddFx(amounts, ReskinItConfig.GlowCostItem, request.Glow, fxBands, scale);
        AddFx(amounts, ReskinItConfig.ShineCostItem, request.Shine, fxBands, scale);

        var lines = new List<CostLine>();
        foreach (var kv in amounts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var shared = Resolve(kv.Key);
            if (shared == null)
                continue;
            var display = Localization.instance?.Localize(shared.m_name) ?? shared.m_name;
            lines.Add(new CostLine(kv.Key, shared.m_name, display, kv.Value, shared.m_icons != null && shared.m_icons.Length > 0 ? shared.m_icons[0] : null));
        }

        return lines;
    }

    static void AddFx(Dictionary<string, int> amounts, string prefab, int step, List<(float Upper, int Amount)> bands, float scale)
    {
        if (step <= 0 || string.IsNullOrWhiteSpace(prefab) || scale <= 0f)
            return;
        var band = Band(bands, step);
        if (band <= 0)
            return;
        var n = Mathf.Max(1, Mathf.CeilToInt(band * scale));
        amounts[prefab] = amounts.TryGetValue(prefab, out var have) ? have + n : n;
    }

    /// <summary>Chest and leg armor are big: their model color costs double.</summary>
    static float SizeMultiplier(ItemDrop.ItemData? item) =>
        item?.m_shared?.m_itemType is ItemDrop.ItemData.ItemType.Chest or ItemDrop.ItemData.ItemType.Legs ? 2f : 1f;

    /// <summary>Channel strengths 0..1 for a tint. White (no tint) is free; darkness feeds black and gray, saturation feeds the hue channels,
    /// and a brightness boost above 1 feeds white.</summary>
    public static Dictionary<string, float> Strengths(Color tint)
    {
        var result = new Dictionary<string, float>();
        var boost = ItemLookService.BoostOf(tint);
        var r = Mathf.Clamp01(tint.r / boost);
        var g = Mathf.Clamp01(tint.g / boost);
        var b = Mathf.Clamp01(tint.b / boost);
        var max = Mathf.Max(r, Mathf.Max(g, b));
        var min = Mathf.Min(r, Mathf.Min(g, b));
        var darkness = 1f - max;
        var saturation = max <= 0.0001f ? 0f : (max - min) / max;

        if (darkness > 0f)
        {
            result["black"] = darkness * darkness;
            result["gray"] = 4f * darkness * (1f - darkness) * (1f - saturation);
        }

        if (saturation > 0f)
        {
            Color.RGBToHSV(new Color(r, g, b), out var h, out _, out _);
            var pos = h * 6f;
            var sector = Mathf.FloorToInt(pos) % 6;
            var t = pos - Mathf.Floor(pos);
            Spread(result, Wheel[sector], saturation * (1f - t));
            Spread(result, Wheel[(sector + 1) % 6], saturation * t);
        }

        if (boost > 1.005f)
            result["white"] = Mathf.Clamp01((boost - 1f) / (ItemLookService.MaxTintBoost - 1f));
        return result;
    }

    static void Spread(Dictionary<string, float> result, string channel, float strength)
    {
        if (strength <= 0f)
            return;
        if (channel == "magenta")
        {
            Add(result, "red", strength * 0.5f);
            Add(result, "blue", strength * 0.5f);
        }
        else
        {
            Add(result, channel, strength);
        }
    }

    static void Add(Dictionary<string, float> d, string key, float v) => d[key] = (d.TryGetValue(key, out var have) ? have : 0f) + v;

    /// <summary>The first band whose upper bound holds the value; beyond the last band, the last amount.</summary>
    static int Band(List<(float Upper, int Amount)> bands, float value)
    {
        foreach (var (upper, amount) in bands)
            if (value <= upper)
                return amount;
        return bands.Count > 0 ? bands[bands.Count - 1].Amount : 0;
    }

    public static Dictionary<string, string> ParseTable(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (string.IsNullOrWhiteSpace(text) ? DefaultTable : text).Split(','))
        {
            var kv = part.Split('=');
            if (kv.Length == 2 && kv[0].Trim().Length > 0 && kv[1].Trim().Length > 0)
                map[kv[0].Trim()] = kv[1].Trim();
        }

        return map;
    }

    public static List<(float Upper, int Amount)> ParseBands(string text, string fallback)
    {
        var list = new List<(float, int)>();
        foreach (var part in (string.IsNullOrWhiteSpace(text) ? fallback : text).Split(','))
        {
            var kv = part.Split(':');
            if (kv.Length == 2
                && float.TryParse(kv[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var upper)
                && int.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount))
                list.Add((upper, Mathf.Max(0, amount)));
        }

        if (list.Count == 0 && fallback != text)
            return ParseBands(fallback, fallback);
        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return list;
    }

    /// <summary>An item's shared data from the game's own item database (mods register theirs there too). Warns once for a bad name.</summary>
    public static ItemDrop.ItemData.SharedData? Resolve(string prefab)
    {
        var shared = ObjectDB.instance?.GetItemPrefab(prefab)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
        if (shared == null && ObjectDB.instance != null && Warned.Add(prefab))
            ReskinItPlugin.Log?.LogWarning($"Pigment item '{prefab}' is not an item prefab; it costs nothing until fixed.");
        return shared;
    }
}
