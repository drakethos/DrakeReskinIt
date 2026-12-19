using System.Collections.Generic;
using System.Linq;
using DrakeModsLibs.Progression;

namespace DrakesReskinIt;

/// <summary>
/// What an apply costs. <see cref="CostMode.Flat"/>: one item, one amount (<see cref="ReskinItConfig"/>). <see cref="CostMode.Pigments"/>: the pigment bill from <see cref="PigmentCost"/> for what the player changed. DevCommands <c>nocost</c> skips payment.
/// </summary>
internal static class ReskinCost
{
    static string? _warnedFor;

    static bool Pigment => ReskinItConfig.CostMode != CostMode.Flat;

    /// <summary>True when a cost must be paid for an apply right now.</summary>
    public static bool Applies(Player? player, CostRequest? request = null)
    {
        if (!ReskinItConfig.CostEnabled || player == null || player.NoCostCheat())
            return false;
        return Pigment ? PigmentCost.Compute(request).Count > 0 : TryResolve(out _, out _);
    }

    /// <summary>Rich-text cost line for the panel, or empty when free.</summary>
    public static string Describe(Player? player, CostRequest? request = null)
    {
        if (!Applies(player, request))
            return "";
        if (Pigment)
            return DescribePigments(player!, PigmentCost.Compute(request));

        TryResolve(out var sharedName, out var displayName);
        var need = ReskinItConfig.CostAmount;
        var have = player!.GetInventory()?.CountItems(sharedName) ?? 0;
        var color = have >= need ? "lime" : "red";
        return $"Cost: {need}x {displayName}  <color={color}>(have {have})</color>";
    }

    /// <summary>One item of the bill for the window: icon, how many, how many you have, and whether the player is short.</summary>
    public readonly struct Chip
    {
        public readonly UnityEngine.Sprite? Icon;
        public readonly string Name;
        public readonly int Amount, Have;
        public readonly bool NotFound;

        public Chip(UnityEngine.Sprite? icon, string name, int amount, int have, bool notFound)
        {
            Icon = icon;
            Name = name;
            Amount = amount;
            Have = have;
            NotFound = notFound;
        }

        public bool Short => NotFound || Have < Amount;
    }

    /// <summary>The cost as structured chips (empty when free), for the window's icon row.</summary>
    public static List<Chip> Bill(Player? player, CostRequest? request = null)
    {
        var chips = new List<Chip>();
        if (!Applies(player, request))
            return chips;
        var inv = player!.GetInventory();
        if (!Pigment)
        {
            var shared = ObjectDB.instance?.GetItemPrefab(ReskinItConfig.CostItem)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
            if (shared != null)
                chips.Add(new Chip(shared.m_icons != null && shared.m_icons.Length > 0 ? shared.m_icons[0] : null,
                    Localization.instance?.Localize(shared.m_name) ?? shared.m_name, ReskinItConfig.CostAmount, inv?.CountItems(shared.m_name) ?? 0, false));
            return chips;
        }

        foreach (var line in PigmentCost.Compute(request))
            chips.Add(new Chip(line.Icon, line.DisplayName, line.Amount, inv?.CountItems(line.SharedName) ?? 0, false));

        return chips;
    }

    static string DescribePigments(Player player, List<CostLine> lines)
    {
        var inv = player.GetInventory();
        var parts = new List<string>();
        foreach (var line in lines)
        {
            var have = inv?.CountItems(line.SharedName) ?? 0;
            parts.Add($"{line.Amount}x {line.DisplayName} <color={(have >= line.Amount ? "lime" : "red")}>(have {have})</color>");
        }

        return "Cost: " + string.Join(", ", parts);
    }

    public static bool TryPay(Player player, out string error, CostRequest? request = null)
    {
        error = "";
        if (!Applies(player, request))
            return true;
        return Pigment ? TryPayPigments(player, PigmentCost.Compute(request), out error) : TryPayFlat(player, out error);
    }

    static bool TryPayFlat(Player player, out string error)
    {
        error = "";
        if (!TryResolve(out var sharedName, out var displayName))
            return true;

        var inv = player.GetInventory();
        var need = ReskinItConfig.CostAmount;
        if (inv == null || inv.CountItems(sharedName) < need)
        {
            error = $"You need {need}x {displayName}";
            return false;
        }

        inv.RemoveItem(sharedName, need, -1, true);
        return true;
    }

    /// <summary>All or nothing: every pigment must be in the backpack before any is taken.</summary>
    static bool TryPayPigments(Player player, List<CostLine> lines, out string error)
    {
        error = "";
        var inv = player.GetInventory();
        var missing = lines.Where(l => (inv?.CountItems(l.SharedName) ?? 0) < l.Amount)
            .Select(l => $"{l.Amount}x {l.DisplayName}").ToList();
        if (inv == null || missing.Count > 0)
        {
            error = "You need " + string.Join(", ", missing);
            return false;
        }

        foreach (var line in lines)
            inv.RemoveItem(line.SharedName, line.Amount, -1, true);
        return true;
    }

    static bool TryResolve(out string sharedName, out string displayName)
    {
        sharedName = displayName = "";
        var prefabName = ReskinItConfig.CostItem;
        var shared = ObjectDB.instance?.GetItemPrefab(prefabName)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
        if (shared == null)
        {
            if (ObjectDB.instance != null && _warnedFor != prefabName)
            {
                _warnedFor = prefabName;
                ReskinItPlugin.Log?.LogWarning($"CostItem '{prefabName}' is not an item prefab; reskins are free until fixed.");
            }
            return false;
        }

        sharedName = shared.m_name;
        displayName = Localization.instance?.Localize(shared.m_name) ?? shared.m_name;
        return true;
    }
}
