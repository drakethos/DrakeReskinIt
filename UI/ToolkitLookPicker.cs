using System;
using System.Collections.Generic;
using System.Linq;
using DrakeModsLibs.API;
using DrakeModsLibs.Display;
using DrakeModsLibs.UI;
using DrakeModsLibs.UI.Toolkit;
using UnityEngine;
using UnityEngine.UIElements;

namespace DrakesReskinIt.UI;

/// <summary>
/// The look picker in the suite's new look (a <see cref="UkWindow"/>): the same behaviour as <see cref="ClassicLookPickerPanel"/>,
/// laid out as two columns. Left: mode (Icon / Model / Both), before and after for each part with a colour button (a real colour
/// picker), presets, cost. Right: category chips, search, and the grid. Nothing is written to the item until Apply; one Apply
/// charges the cost once. Confirm and name-prompt popups are the shared Libs ones, which draw in the same look.
/// </summary>
internal sealed class ToolkitLookPicker
{
    enum PickMode { Icon, Model, Both }

    const string FilterAll = "All";
    const string FilterSameType = "Same type";
    const string FilterFavorites = "Favorites";
    const string FilterRecent = "Recent";
    static readonly string[] SortNames = { "Sort: Category", "Sort: Name A-Z", "Sort: Unlocked first" };
    const float CellSize = 52f;

    static readonly Color SlotColor = new(0.17f, 0.13f, 0.10f, 0.95f);
    static readonly Color SlotHoverColor = new(0.27f, 0.21f, 0.16f, 0.95f);
    static readonly Color LockedSlotColor = new(0.10f, 0.08f, 0.06f, 0.95f);
    static readonly Color LockedIconColor = new(0f, 0f, 0f, 0.85f); // silhouette, like vanilla unknown recipes

    static readonly string[] Filters =
        new[] { FilterAll, FilterSameType, FilterFavorites, FilterRecent }.Concat(Enum.GetNames(typeof(IconCategory))).ToArray();

    static readonly System.Reflection.MethodInfo? SetupEquipmentMethod =
        HarmonyLib.AccessTools.Method(typeof(Humanoid), "SetupEquipment");

    static readonly DrakeConfirmPanel ResetConfirm = new DrakeConfirmPanel("drakes_reskinit_reset_confirm", null);
    static readonly DrakeTextPromptPanel PresetPrompt = new DrakeTextPromptPanel("drakes_reskinit_preset_prompt");

    readonly UkWindow _window;
    readonly UkSegmented _modeSegmented;
    readonly VisualElement _bigIcon;
    readonly VisualElement _iconWas;
    readonly VisualElement _iconNow;
    readonly VisualElement _modelWas;
    readonly VisualElement _modelNow;
    readonly VisualElement _modelRow;
    readonly Button _iconColorButton;
    readonly Button _modelColorButton;
    readonly VisualElement _iconColorDot;
    readonly VisualElement _modelColorDot;
    readonly Label _source;
    readonly Label _cost;
    readonly VisualElement _costRow;
    List<ReskinCost.Chip> _costChips = new();
    string _costSignature = "";
    readonly Label _hoverLine;
    readonly UkDropdown _presets;
    readonly UkDropdown _sort;
    int _sortMode;
    readonly UkField _search;
    readonly Button _apply;
    readonly Button _reset;
    readonly VisualElement _filterRow;
    readonly ScrollView _scroll;
    readonly UkPopover _colorPopover;
    readonly UkColorPicker _colorPicker;
    readonly UkSlider _boost;
    readonly UkSlider _glowSlider, _shineSlider;
    readonly VisualElement _fxHost;
    readonly VisualElement _boostHost;
    readonly Dictionary<string, Button> _filterButtons = new();
    readonly List<Cell> _cells = new();
    readonly Dictionary<IconCatalogEntry, string> _localizedNames = new();

    ItemDrop.ItemData? _item;
    PickMode _mode;
    IconCatalogEntry? _pendingIcon, _pendingModel;
    Color? _pendingIconTint, _pendingModelTint;
    bool _iconTintDirty, _modelTintDirty;
    bool _fxDirty;
    int _pendingGlow, _pendingShine;
    bool _colorForModel;
    Color _tintBase = Color.white; // colour picker value; the model tint is base x boost
    float _tintBoost = 1f;
    string? _lastPreset;
    string _filter = FilterSameType;
    int _visibleCount, _unlockedCount;
    Action? _onClosed;

    public bool IsOpen => _window.IsOpen;

    bool HasPending => _pendingIcon != null || _pendingModel != null || _iconTintDirty || _modelTintDirty || _fxDirty;
    bool CanIcon => CustomizeLibsAPI.CanReskinIcon(_item, Player.m_localPlayer);
    bool CanModel => CustomizeLibsAPI.CanReskinModel(_item, Player.m_localPlayer);
    bool CanColor => CustomizeLibsAPI.CanRecolor(_item, Player.m_localPlayer);

    public ToolkitLookPicker()
    {
        _window = new UkWindow("drakes_reskinit_picker", 980f);
        _window.Closed = () =>
        {
            ClosePopovers();
            _item = null;
            ClearPending();
            var closed = _onClosed;
            _onClosed = null;
            closed?.Invoke();
        };
        _window.EscapeHandler = () =>
        {
            if (!_colorPopover!.IsOpen)
                return false;
            _colorPopover.Close();
            return true;
        };

        var columns = new VisualElement().Row(Align.FlexStart);
        _window.Body.Add(columns);

        // ---------------- left column
        var left = new VisualElement().Column();
        left.style.width = 340;
        left.style.flexShrink = 0;
        left.style.marginRight = 22;
        columns.Add(left);

        var well = new VisualElement().Fill(UkTheme.Field).Round(UkTheme.Radius + 2).Border(UkTheme.LineSoft);
        well.style.height = 150;
        well.style.alignItems = Align.Center;
        well.style.justifyContent = Justify.Center;
        _bigIcon = new VisualElement { pickingMode = PickingMode.Ignore }.Size(104, 104);
        well.Add(_bigIcon);
        left.Add(well);

        _modeSegmented = new UkSegmented("Icon", "Model", "Both");
        _modeSegmented.Root.style.marginTop = 12;
        _modeSegmented.Changed = i => SetMode((PickMode)i);
        left.Add(_modeSegmented.Root);

        left.Add(PartRow("Icon", out _iconWas, out _iconNow, out _iconColorButton, out _iconColorDot, () => OpenColor(model: false)));
        _modelRow = PartRow("Model", out _modelWas, out _modelNow, out _modelColorButton, out _modelColorDot, () => OpenColor(model: true));
        left.Add(_modelRow);

        _source = UkControls.Text("", 13, UkTheme.TextMuted);
        _source.style.marginTop = 10;
        left.Add(_source);

        // Presets: pick one to load it into the preview; Save / Delete.
        var presetRow = new VisualElement().Row();
        presetRow.style.marginTop = 14;
        _presets = new UkDropdown(_window.Card, _window.Tips, 170f);
        _presets.Changed = LoadPreset;
        _presets.Root.style.marginRight = 8;
        presetRow.Add(_presets.Root);
        var save = UkControls.MakeButton("Save", SavePreset, UkButtonKind.Secondary);
        save.style.height = UkTheme.Target + 2;
        save.style.marginRight = 6;
        presetRow.Add(save);
        var delete = UkControls.MakeButton("Delete", DeletePreset, UkButtonKind.Secondary);
        delete.style.height = UkTheme.Target + 2;
        presetRow.Add(delete);
        left.Add(presetRow);

        // Share a look as a short code: copy the one in the preview, or paste a friend's.
        var codeRow = new VisualElement().Row();
        codeRow.style.marginTop = 6;
        var copyCode = UkControls.MakeButton("Copy code", CopyCode, UkButtonKind.Secondary);
        copyCode.style.height = UkTheme.Target + 2;
        copyCode.style.marginRight = 6;
        codeRow.Add(copyCode);
        var pasteCode = UkControls.MakeButton("Paste code", PasteCode, UkButtonKind.Secondary);
        pasteCode.style.height = UkTheme.Target + 2;
        codeRow.Add(pasteCode);
        left.Add(codeRow);

        // ---------------- right column
        var right = new VisualElement().Column().Grow();
        columns.Add(right);

        _filterRow = new VisualElement().Row(Align.FlexStart);
        _filterRow.style.flexWrap = Wrap.Wrap;
        foreach (var filter in Filters)
        {
            var captured = filter;
            var chip = UkControls.MakeButton(filter, () => SetFilter(captured), UkButtonKind.Ghost);
            chip.style.height = 32;
            chip.style.fontSize = 14;
            chip.style.paddingLeft = chip.style.paddingRight = 12;
            chip.style.marginRight = 4;
            chip.style.marginBottom = 4;
            _filterButtons[filter] = chip;
            _filterRow.Add(chip);
        }

        right.Add(_filterRow);

        _search = new UkField("Search", multiline: false, tips: _window.Tips);
        _search.Root.style.marginTop = 6;
        _search.Changed = _ => RefreshGrid();
        right.Add(_search.Root);

        var toolRow = new VisualElement().Row();
        toolRow.style.marginTop = 6;
        _sort = new UkDropdown(_window.Card, _window.Tips, 190f);
        _sort.SetOptions(new List<string>(SortNames), 0);
        _sort.Changed = i => { _sortMode = i; RefreshGrid(); };
        _sort.Root.style.marginRight = 8;
        toolRow.Add(_sort.Root);
        var fav = UkControls.MakeButton("Favorite", ToggleFavorite, UkButtonKind.Secondary);
        fav.style.height = UkTheme.Target;
        fav.style.marginRight = 6;
        toolRow.Add(fav);
        var random = UkControls.MakeButton("Random", PickRandom, UkButtonKind.Secondary);
        random.style.height = UkTheme.Target;
        toolRow.Add(random);
        right.Add(toolRow);

        _scroll = new ScrollView(ScrollViewMode.Vertical) { verticalScrollerVisibility = ScrollerVisibility.Hidden };
        _scroll.style.height = 300;
        _scroll.style.marginTop = 10;
        _scroll.Fill(UkTheme.Field).Round(UkTheme.Radius + 2).Border(UkTheme.LineSoft);
        _scroll.contentContainer.style.flexDirection = FlexDirection.Row;
        _scroll.contentContainer.style.flexWrap = Wrap.Wrap;
        _scroll.contentContainer.style.alignContent = Align.FlexStart;
        _scroll.contentContainer.style.paddingTop = _scroll.contentContainer.style.paddingBottom = 6;
        _scroll.contentContainer.style.paddingLeft = _scroll.contentContainer.style.paddingRight = 6;
        right.Add(_scroll);

        _hoverLine = UkControls.Text("", 14, UkTheme.TextMuted, wrap: false);
        _hoverLine.style.marginTop = 8;
        right.Add(_hoverLine);

        // ---------------- colour popover: a real picker, and (for the model) a brightness boost
        _colorPopover = new UkPopover(_window.Card, 330f);
        _colorPicker = new UkColorPicker { Picked = hex =>
        {
            if (UkColorPicker.TryParse(hex, out var color))
                SetPendingTint(_colorForModel, color);
        } };
        _colorPopover.Content.Add(_colorPicker.Root);
        _boostHost = new VisualElement().Column();
        _boostHost.style.marginTop = 12;
        _boost = new UkSlider("Brightness", 1f, ItemLookService.MaxTintBoost, 1f, v => "x" + v.ToString("0.0"));
        _boost.Changed = SetBoost;
        _boostHost.Add(_boost.Root);
        _colorPopover.Content.Add(_boostHost);

        // Glow and shine: model only, steps 0..15.
        _fxHost = new VisualElement().Column();
        _fxHost.style.marginTop = 8;
        _glowSlider = new UkSlider("Glow", 0f, ItemLookService.FxSteps, 0f, v => Mathf.RoundToInt(v / ItemLookService.FxSteps * 100f) + "%");
        _glowSlider.Changed = v => { EffectiveFx(out _, out var sh); SetFx(Mathf.RoundToInt(v), sh); };
        _fxHost.Add(_glowSlider.Root);
        _shineSlider = new UkSlider("Shine", 0f, ItemLookService.FxSteps, 0f, v => Mathf.RoundToInt(v / ItemLookService.FxSteps * 100f) + "%");
        _shineSlider.Changed = v => { EffectiveFx(out var gl, out _); SetFx(gl, Mathf.RoundToInt(v)); };
        _fxHost.Add(_shineSlider.Root);
        left.Insert(left.IndexOf(_modelRow) + 1, _fxHost); // under the Model row, not in the popover: always in view
        var noColor = UkControls.MakeButton("No color", () => SetPendingTint(_colorForModel, Color.white), UkButtonKind.Secondary);
        noColor.style.marginTop = 12;
        _colorPopover.Content.Add(noColor);

        // A click anywhere else closes an open list or popover.
        _window.Card.RegisterCallback<PointerDownEvent>(e =>
        {
            var target = e.target as VisualElement;
            if (_presets.IsOpen && !_presets.Contains(target))
                _presets.Close();
            if (_colorPopover.IsOpen && !_colorPopover.Contains(target) && !_iconColorButton.Contains(target) && !_modelColorButton.Contains(target))
                _colorPopover.Close();
        }, TrickleDown.TrickleDown);

        // ---------------- footer
        _reset = UkControls.MakeButton("Reset", ResetLook, UkButtonKind.Secondary);
        _window.Footer.Add(_reset);
        _cost = UkControls.Text("", 14, UkTheme.TextMuted, wrap: false);
        _cost.Show(false); // plain-text copy of the bill; the chips below are what the player sees
        _window.Footer.Add(_cost);
        _costRow = new VisualElement().Row();
        _costRow.style.marginLeft = 16;
        _costRow.style.flexGrow = 1;
        _costRow.style.flexWrap = Wrap.Wrap;
        _window.Footer.Add(_costRow);
        var close = UkControls.MakeButton("Close", () => _window.Close(), UkButtonKind.Secondary);
        close.style.marginRight = 8;
        _window.Footer.Add(close);
        _apply = UkControls.MakeButton("Apply", Apply, UkButtonKind.Primary, 120f);
        _window.Footer.Add(_apply);
        _window.ShowFooter(true);
    }

    /// <summary>"Icon   [was] > [now]   Color": one part of the item.</summary>
    VisualElement PartRow(string label, out VisualElement was, out VisualElement now, out Button colorButton, out VisualElement dot, Action onColor)
    {
        var row = new VisualElement().Row();
        row.style.marginTop = 12;
        var name = UkControls.Text(label, 15, UkTheme.TextMuted, heading: true, wrap: false);
        name.style.width = 64;
        row.Add(name);
        was = SpriteTile(44);
        row.Add(was);

        // A drawn arrow: the font has none.
        var arrow = new VisualElement { pickingMode = PickingMode.Ignore }.Size(9, 9);
        arrow.style.borderRightWidth = arrow.style.borderBottomWidth = 2;
        arrow.style.borderRightColor = arrow.style.borderBottomColor = UkTheme.TextMuted;
        arrow.style.rotate = new Rotate(new Angle(-45f, AngleUnit.Degree));
        arrow.style.marginLeft = arrow.style.marginRight = 12;
        row.Add(arrow);

        now = SpriteTile(44);
        row.Add(now);
        row.Add(UkControls.Spacer());

        var colorLabel = UkControls.Text("Color", 15, UkTheme.TextMuted, heading: true, wrap: false);
        colorLabel.style.marginRight = 8;
        row.Add(colorLabel);
        dot = new VisualElement { pickingMode = PickingMode.Ignore }.Size(14, 14).Round(7).Border(new Color(1f, 1f, 1f, 0.3f));
        dot.style.marginRight = 8;
        dot.style.backgroundColor = Color.white;

        // The same rainbow disc as the text-format bar.
        colorButton = UkControls.MakeButton("", onColor, UkButtonKind.Ghost, 36f);
        colorButton.style.height = 34;
        colorButton.style.paddingLeft = colorButton.style.paddingRight = 0;
        colorButton.style.alignItems = Align.Center;
        colorButton.style.justifyContent = Justify.Center;
        var disc = new VisualElement { pickingMode = PickingMode.Ignore }.Size(24, 24).Round(12);
        disc.style.backgroundImage = new StyleBackground(UkRichToolbar.RainbowTexture());
        disc.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        disc.Border(new Color(1f, 1f, 1f, 0.35f));
        colorButton.Add(disc);
        row.Add(colorButton);
        return row;
    }

    static VisualElement SpriteTile(float size)
    {
        var tile = new VisualElement { pickingMode = PickingMode.Ignore }.Size(size, size).Fixed().Fill(UkTheme.Field).Round(UkTheme.RadiusSmall).Border(UkTheme.LineSoft);
        var image = new VisualElement { pickingMode = PickingMode.Ignore };
        image.style.flexGrow = 1;
        image.style.marginLeft = image.style.marginRight = image.style.marginTop = image.style.marginBottom = 4;
        tile.Add(image);
        return tile;
    }

    // ── Open / close ────────────────────────────────────────────────────────

    public void Open(ItemDrop.ItemData item, Action? onClosed)
    {
        _item = item;
        _onClosed = onClosed;
        ClearPending();
        ClosePopovers();
        _filter = FilterSameType;
        _mode = CanIcon && CanModel ? PickMode.Both : CanModel ? PickMode.Model : PickMode.Icon;
        _search.SetValue("");
        _sortMode = 0;
        _sort.SetIndex(0);

        RefreshControls();
        RefreshPresets();
        RefreshGrid();
        RefreshPreview();
        _window.ShowTabs(ReskinItPlugin.TabId);
        _window.Open();
    }

    /// <summary>Tab host switched away: hide without notifying.</summary>
    public void CloseSilent()
    {
        ClosePopovers();
        if (ResetConfirm.IsOpen)
            ResetConfirm.Close();
        if (PresetPrompt.IsOpen)
            PresetPrompt.Close();
        _item = null;
        ClearPending();
        _onClosed = null;
        _window.CloseSilent();
    }

    /// <summary>User closed (button / Escape / inventory closed): fires onClosed so the tab host releases.</summary>
    public void Close() => _window.Close();

    void ClosePopovers()
    {
        _colorPopover.Close();
        _presets.Close();
        _sort.Close();
    }

    /// <summary>Per-frame guard from the plugin.</summary>
    public void Tick()
    {
        if (!IsOpen)
            return;
        if (!InventoryGui.IsVisible() || !ReskinItPlugin.IsInLocalInventory(_item))
        {
            Close();
            return;
        }

        if (Time.frameCount % 30 == 0)
            RefreshCost();
    }

    // ── Actions ─────────────────────────────────────────────────────────────

    void SetMode(PickMode mode)
    {
        _mode = mode;
        // A pick that no longer applies to this mode is dropped.
        if (mode == PickMode.Icon) _pendingModel = null;
        if (mode == PickMode.Model) _pendingIcon = null;
        if (mode != PickMode.Icon)
            _filter = FilterSameType;
        RefreshControls();
        RefreshGrid();
        RefreshPreview();
    }

    void SetFilter(string filter)
    {
        _filter = filter;
        RefreshControls();
        RefreshGrid();
    }

    void Select(IconCatalogEntry entry)
    {
        if (_mode != PickMode.Model)
            _pendingIcon = entry;
        if (_mode != PickMode.Icon)
            _pendingModel = ItemLookService.IsModelCompatible(_item, entry) ? entry : null;
        RefreshSelectionOutline();
        RefreshPreview();
    }

    void OpenColor(bool model)
    {
        if (_item == null)
            return;
        if (!CanColor)
        {
            Say("Colors are turned off for this item");
            return;
        }

        // A boosted model tint is base color x boost: the picker edits the base, the slider the boost.
        var current = (model ? EffectiveModelTint() : EffectiveIconTint()) ?? Color.white;
        _colorForModel = model;
        _tintBoost = model ? ItemLookService.BoostOf(current) : 1f;
        _tintBase = new Color(current.r / _tintBoost, current.g / _tintBoost, current.b / _tintBoost, 1f);
        _colorPicker.SetColor(UkColorPicker.ToHex(_tintBase));
        _boostHost.Show(model);
        if (model)
            _boost.SetValueWithoutNotify(_tintBoost);
        _colorPopover.Toggle(model ? _modelColorButton : _iconColorButton);
    }

    void SetFx(int glow, int shine)
    {
        _pendingGlow = glow;
        _pendingShine = shine;
        _fxDirty = true;
        RefreshPreview();
    }

    void EffectiveFx(out int glow, out int shine)
    {
        if (_fxDirty) { glow = _pendingGlow; shine = _pendingShine; }
        else CustomizeLibsAPI.GetModelFx(_item, out glow, out shine);
    }

    void SetBoost(float boost)
    {
        _tintBoost = boost;
        SetPendingTint(model: true, _tintBase);
    }

    void SetPendingTint(bool model, Color c)
    {
        _tintBase = new Color(c.r, c.g, c.b, 1f);
        var boost = model ? _tintBoost : 1f;
        Color? tint = IsWhite(c) && boost < 1.005f ? null : new Color(c.r * boost, c.g * boost, c.b * boost, 1f);
        if (model)
        {
            _pendingModelTint = tint;
            _modelTintDirty = true;
        }
        else
        {
            _pendingIconTint = tint;
            _iconTintDirty = true;
        }

        RefreshPreview();
    }

    void Apply()
    {
        var player = Player.m_localPlayer;
        if (_item == null || player == null)
            return;
        if (!HasPending)
        {
            Say("Pick an icon, model or color first");
            return;
        }

        var error = ReskinApply.TryApply(_item, player, _pendingIcon, _pendingModel,
            _iconTintDirty, _pendingIconTint, _modelTintDirty, _pendingModelTint, _fxDirty, _pendingGlow, _pendingShine);
        if (error != null)
        {
            Say(error);
            return;
        }

        ReskinFavorites.AddRecent(_pendingIcon?.SourceRef);
        ReskinFavorites.AddRecent(_pendingModel?.SourceRef);
        ClearPending();
        _colorPopover.Close();
        Say("Reskinned");
        RefreshSelectionOutline();
        RefreshPreview();
    }

    void ResetLook()
    {
        if (_item == null)
            return;
        if (HasPending)
        {
            ClearPending();
            RefreshSelectionOutline();
            RefreshPreview();
            return;
        }
        if (!HasAppliedLook(_item))
            return;

        var item = _item;
        var body = ReskinItConfig.CostEnabled
            ? "Restore the original icon, model and colors? The reskin cost is not refunded."
            : "Restore the original icon, model and colors?";
        ResetConfirm.Show("Reset look", body, onYes: () =>
        {
            if (_item != item || Player.m_localPlayer == null)
                return;
            ReskinApply.Reset(item, Player.m_localPlayer);
            Say("Original look restored");
            RefreshPreview();
        }, yesLabel: "Reset", noLabel: "Cancel");
    }

    // ── Presets (saved on this PC) ──────────────────────────────────────────

    void LoadPreset(int index)
    {
        if (_item == null || index <= 0 || index > ReskinPresets.All.Count)
            return;
        var preset = ReskinPresets.All[index - 1];
        _lastPreset = preset.Name;
        _presets.SetIndex(0);

        var unlocks = ReskinUnlocks.Begin(Player.m_localPlayer);
        var skipped = new List<string>();
        ClearPending();

        var icon = FindEntry(preset.IconRef);
        if (icon != null)
        {
            if (CanIcon && ReskinUnlocks.LockReason(icon, unlocks) == null) _pendingIcon = icon;
            else skipped.Add("icon");
        }
        var model = FindEntry(preset.ModelRef);
        if (model != null)
        {
            if (CanModel && ItemLookService.IsModelCompatible(_item, model) && ReskinUnlocks.LockReason(model, unlocks) == null) _pendingModel = model;
            else skipped.Add("model");
        }
        if (CanColor)
        {
            _pendingIconTint = preset.IconTint;
            _pendingModelTint = ItemLookService.IsEquippable(_item) ? preset.ModelTint : null;
            _iconTintDirty = _modelTintDirty = true;
            _fxDirty = true;
            _pendingGlow = ItemLookService.IsEquippable(_item) ? preset.Glow : 0;
            _pendingShine = ItemLookService.IsEquippable(_item) ? preset.Shine : 0;
        }
        else if (preset.IconTint != null || preset.ModelTint != null)
        {
            skipped.Add("colors");
        }

        Say(skipped.Count == 0
            ? $"Loaded \"{preset.Name}\". Press Apply to use it."
            : $"Loaded \"{preset.Name}\" without its {string.Join(" and ", skipped)} (doesn't fit or not unlocked).");
        RefreshSelectionOutline();
        RefreshPreview();
    }

    void SavePreset()
    {
        if (_item == null)
            return;
        var suggested = _lastPreset ?? CustomizeLibsAPI.GetDisplayNameForUi(_item, localize: true);
        PresetPrompt.Show("Save preset", suggested, name =>
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || _item == null)
                return;
            ReskinPresets.Save(CurrentLook(name));
            _lastPreset = name;
            RefreshPresets();
            Say($"Saved preset \"{name}\"");
        }, charLimit: 32, okLabel: "Save");
    }

    ReskinPreset CurrentLook(string name) => new ReskinPreset
    {
        Name = name,
        IconRef = _pendingIcon?.SourceRef ?? CustomizeLibsAPI.GetIconOverride(_item!),
        ModelRef = _pendingModel?.SourceRef ?? CustomizeLibsAPI.GetModelOverride(_item!),
        IconTint = EffectiveIconTint(),
        ModelTint = EffectiveModelTint(),
        Glow = FxNow().Glow,
        Shine = FxNow().Shine,
    };

    (int Glow, int Shine) FxNow()
    {
        EffectiveFx(out var g, out var s);
        return (g, s);
    }

    void CopyCode()
    {
        if (_item == null)
            return;
        var look = CurrentLook(_lastPreset ?? CustomizeLibsAPI.GetDisplayNameForUi(_item, localize: true));
        if (look.IconRef == null && look.ModelRef == null && look.IconTint == null && look.ModelTint == null)
        {
            Say("Nothing to share yet: pick an icon, model or color first");
            return;
        }
        GUIUtility.systemCopyBuffer = ReskinPresets.Encode(look);
        Say("Look code copied. Paste it to a friend");
    }

    void PasteCode()
    {
        if (!ReskinPresets.TryDecode(GUIUtility.systemCopyBuffer, out var shared))
        {
            Say("Your clipboard has no ReskinIt look code");
            return;
        }
        PresetPrompt.Show("Import preset", shared.Name.Length > 0 ? shared.Name : "Shared look", name =>
        {
            name = (name ?? "").Trim();
            if (name.Length == 0)
                return;
            shared.Name = name;
            ReskinPresets.Save(shared);
            RefreshPresets();
            Say($"Imported \"{name}\". Pick it in the Presets list");
        }, charLimit: 32, okLabel: "Import");
    }

    // ── Favorites and random ────────────────────────────────────────────────

    void ToggleFavorite()
    {
        var entry = _pendingModel ?? _pendingIcon;
        if (entry == null)
        {
            Say("Click a look in the grid first, then Favorite stars it");
            return;
        }
        Say(ReskinFavorites.Toggle(entry.SourceRef) ? $"Starred {NameOf(entry)}" : $"Unstarred {NameOf(entry)}");
        RefreshGrid();
    }

    void PickRandom()
    {
        var pool = _cells.Where(c => c.Entry != null && c.Lock == null).Select(c => c.Entry!).ToList();
        if (pool.Count == 0)
        {
            Say("No looks to pick from");
            return;
        }
        var entry = pool[UnityEngine.Random.Range(0, pool.Count)];
        Select(entry);
        Say($"Random: {NameOf(entry)}");
    }

    void DeletePreset()
    {
        if (_lastPreset == null || ReskinPresets.Find(_lastPreset) == null)
        {
            Say("Load a preset first, then Delete removes it");
            return;
        }

        var name = _lastPreset;
        ResetConfirm.Show("Delete preset", $"Delete the preset \"{name}\"?", onYes: () =>
        {
            ReskinPresets.Delete(name);
            _lastPreset = null;
            RefreshPresets();
            Say($"Deleted \"{name}\"");
        }, yesLabel: "Delete", noLabel: "Cancel");
    }

    // ── State helpers ───────────────────────────────────────────────────────

    static readonly Color ShortRed = new Color(0.9f, 0.35f, 0.3f, 1f);

    /// <summary>The cost as icon chips: "4x (icon)", red when you are short, dimmed when the pigment is not found yet. Hover for the name and how many you have.</summary>
    void RefreshCost()
    {
        var player = Player.m_localPlayer;
        var request = CurrentRequest();
        _cost.text = ReskinCost.Describe(player, request);
        var chips = ReskinCost.Bill(player, request);
        var signature = string.Join(";", chips.Select(c => $"{c.Name}|{c.Amount}|{c.Have}|{c.NotFound}"));
        if (signature == _costSignature)
            return;
        _costSignature = signature;
        _costChips = chips;
        _costRow.Clear();
        foreach (var chip in chips)
            _costRow.Add(CostChip(chip));
    }

    VisualElement CostChip(ReskinCost.Chip chip)
    {
        var box = new VisualElement().Row(Align.Center).Fill(SlotColor).Round(UkTheme.RadiusSmall).Border(chip.Short ? ShortRed : UkTheme.LineSoft, 1f);
        box.style.paddingLeft = 8;
        box.style.paddingRight = 4;
        box.style.paddingTop = box.style.paddingBottom = 2;
        box.style.marginRight = 6;
        var count = UkControls.Text(chip.Amount + "x", 19, chip.Short ? ShortRed : UkTheme.Text, wrap: false);
        count.style.marginRight = 4;
        box.Add(count);
        var icon = new VisualElement { pickingMode = PickingMode.Ignore }.Size(40, 40).Fixed();
        SetSprite(icon, chip.Icon, chip.NotFound ? LockedIconColor : Color.white);
        box.Add(icon);
        _window.Tips.Attach(box, () => chip.NotFound
            ? $"{chip.Name}: not found yet"
            : $"{chip.Name}: need {chip.Amount}, have {chip.Have}");
        return box;
    }

    /// <summary>What Apply would charge for right now: only the parts picked and not yet applied.</summary>
    CostRequest CurrentRequest() => new CostRequest
    {
        Item = _item,
        IconTint = _iconTintDirty ? _pendingIconTint : null,
        ModelTint = _modelTintDirty ? _pendingModelTint : null,
        Glow = _fxDirty ? _pendingGlow : 0,
        Shine = _fxDirty ? _pendingShine : 0,
    };

    void ClearPending()
    {
        _pendingIcon = _pendingModel = null;
        _pendingIconTint = _pendingModelTint = null;
        _iconTintDirty = _modelTintDirty = false;
        _fxDirty = false;
        _pendingGlow = _pendingShine = 0;
    }

    Color? EffectiveIconTint() => _iconTintDirty ? _pendingIconTint : CustomizeLibsAPI.GetIconTint(_item);
    Color? EffectiveModelTint() => _modelTintDirty ? _pendingModelTint : CustomizeLibsAPI.GetModelTint(_item);

    static bool HasAppliedLook(ItemDrop.ItemData item) =>
        CustomizeLibsAPI.HasIconOverride(item) || CustomizeLibsAPI.GetModelOverride(item) != null
        || CustomizeLibsAPI.GetIconTint(item) != null || CustomizeLibsAPI.GetModelTint(item) != null || HasFx(item);

    static bool HasFx(ItemDrop.ItemData item)
    {
        CustomizeLibsAPI.GetModelFx(item, out var g, out var s);
        return g > 0 || s > 0;
    }

    void RefreshEquipment()
    {
        // Re-run equipment visuals so model swaps and model tints show right away (and sync to others).
        // Humanoid.SetupEquipment is protected in the real game: call it through reflection.
        if (_item != null && _item.m_equipped && Player.m_localPlayer != null)
            SetupEquipmentMethod?.Invoke(Player.m_localPlayer, null);
    }

    static bool IsWhite(Color c) => c.r > 0.99f && c.g > 0.99f && c.b > 0.99f;

    /// <summary>A short message in the window itself (the HUD message would sit under the dimmed screen).</summary>
    void Say(string message) => _window.Toast.Show(message, null, 4f);

    IconCatalogEntry? FindEntry(string? sourceRef) =>
        string.IsNullOrEmpty(sourceRef) ? null : CustomizeLibsAPI.GetIconCatalog().FirstOrDefault(e => e.SourceRef == sourceRef);

    // ── Refresh ─────────────────────────────────────────────────────────────

    void RefreshControls()
    {
        var equippable = ItemLookService.IsEquippable(_item);
        _modeSegmented.Root.Show(CanIcon && CanModel);
        _modeSegmented.SetIndex((int)_mode);

        _modelRow.Show(equippable && (CanModel || CanColor));
        _fxHost.Show(equippable && CanColor);
        _iconColorButton.Show(CanColor);
        _modelColorButton.Show(CanColor && equippable);

        // Models only fit the same slot, so Model/Both lock the grid to Same type.
        var lockToType = _mode != PickMode.Icon || ReskinItConfig.SameTypeOnly;
        foreach (var kv in _filterButtons)
        {
            kv.Value.Show(!lockToType || kv.Key == FilterSameType || kv.Key == FilterFavorites || kv.Key == FilterRecent);
            UkControls.SetKind(kv.Value, kv.Key == _filter ? UkButtonKind.Selected : UkButtonKind.Ghost);
        }
    }

    void RefreshPreview()
    {
        if (_item == null)
            return;
        EffectiveFx(out var glowNow, out var shineNow);
        _glowSlider.SetValueWithoutNotify(glowNow);
        _shineSlider.SetValueWithoutNotify(shineNow);
        var original = OriginalIcon(_item);
        var iconSprite = _pendingIcon?.Sprite ?? _item.GetIcon();
        var iconTint = EffectiveIconTint() ?? Color.white;
        var modelEntry = _pendingModel ?? FindEntry(CustomizeLibsAPI.GetModelOverride(_item));
        var modelTint = EffectiveModelTint() ?? Color.white;

        SetSprite(_bigIcon, iconSprite, iconTint);
        SetSprite(_iconWas, original, Color.white);
        SetSprite(_iconNow, iconSprite, iconTint);
        SetSprite(_modelWas, original, Color.white);
        SetSprite(_modelNow, modelEntry?.Sprite ?? original, modelTint);
        _iconColorDot.style.backgroundColor = iconTint;
        _modelColorDot.style.backgroundColor = modelTint;

        var name = CustomizeLibsAPI.GetDisplayNameForUi(_item, localize: true);
        var badge = HasPending ? "Preview" : HasAppliedLook(_item) ? "Reskinned" : "Original";
        _window.SetHeader(name, badge, iconSprite);
        _source.text = DescribeLook(modelEntry);
        RefreshCost();
        UkControls.SetButtonEnabled(_apply, HasPending);
    }

    string DescribeLook(IconCatalogEntry? modelEntry)
    {
        var iconEntry = _pendingIcon ?? FindEntry(CustomizeLibsAPI.GetIconOverride(_item));
        var parts = new List<string>();
        if (iconEntry != null) parts.Add($"Icon: {NameOf(iconEntry)}");
        if (modelEntry != null) parts.Add($"Model: {NameOf(modelEntry)}");
        return parts.Count == 0 ? "No change" : string.Join("\n", parts);
    }

    void RefreshPresets()
    {
        var options = new List<string> { ReskinPresets.All.Count == 0 ? "No presets" : "Presets..." };
        options.AddRange(ReskinPresets.All.Select(p => p.Name));
        _presets.SetOptions(options, 0);
    }

    void RefreshGrid()
    {
        if (_item == null)
            return;

        var sameType = IconCatalog.CategoryOf(_item);
        var unlocks = ReskinUnlocks.Begin(Player.m_localPlayer);
        var query = (_search.Value ?? "").Trim();
        var entries = CustomizeLibsAPI.GetIconCatalog()
            .Where(e => MatchesFilter(e, sameType))
            .Where(e => query.Length == 0
                        || NameOf(e).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                        || e.PrefabName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(e => (Entry: e, Lock: ReskinUnlocks.LockReason(e, unlocks)))
            .Where(x => x.Lock == null || ReskinItConfig.ShowUndiscovered)
            .ToList();
        entries = SortEntries(entries);

        while (_cells.Count < entries.Count)
            _cells.Add(CreateCell());

        for (var i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            if (i >= entries.Count)
            {
                cell.Entry = null;
                cell.Root.Show(false);
                continue;
            }

            cell.Entry = entries[i].Entry;
            cell.Lock = entries[i].Lock;
            SetSprite(cell.Icon, cell.Entry.Sprite, cell.Lock == null ? Color.white : LockedIconColor);
            cell.Root.style.backgroundColor = cell.Lock == null ? SlotColor : LockedSlotColor;
            cell.Star.Show(ReskinFavorites.IsFavorite(cell.Entry.SourceRef));
            cell.Root.Show(true);
        }

        _visibleCount = entries.Count;
        _unlockedCount = entries.Count(x => x.Lock == null);
        RefreshSelectionOutline();
        ShowCountLine();
        _scroll.scrollOffset = Vector2.zero;
    }

    List<(IconCatalogEntry Entry, string? Lock)> SortEntries(List<(IconCatalogEntry Entry, string? Lock)> list)
    {
        var recent = ReskinFavorites.Recent;
        // Stars always come first; the Recent filter is newest first; otherwise the chosen sort.
        IOrderedEnumerable<(IconCatalogEntry Entry, string? Lock)> ordered = _filter == FilterRecent
            ? list.OrderBy(x => recent.ToList().IndexOf(x.Entry.SourceRef))
            : list.OrderBy(x => ReskinFavorites.IsFavorite(x.Entry.SourceRef) ? 0 : 1);
        if (_filter != FilterRecent)
            ordered = _sortMode switch
            {
                1 => ordered.ThenBy(x => NameOf(x.Entry), StringComparer.OrdinalIgnoreCase),
                2 => ordered.ThenBy(x => x.Lock == null ? 0 : 1).ThenBy(x => x.Entry.Category).ThenBy(x => NameOf(x.Entry), StringComparer.OrdinalIgnoreCase),
                _ => ordered.ThenBy(x => x.Entry.Category).ThenBy(x => NameOf(x.Entry), StringComparer.OrdinalIgnoreCase),
            };
        return ordered.ToList();
    }

    bool MatchesFilter(IconCatalogEntry e, IconCategory sameType)
    {
        if (_mode != PickMode.Icon && !ItemLookService.IsModelCompatible(_item, e))
            return false;
        if (_filter == FilterFavorites || _filter == FilterRecent)
        {
            if (_mode == PickMode.Icon && ReskinItConfig.SameTypeOnly && e.Category != sameType)
                return false;
            return _filter == FilterFavorites ? ReskinFavorites.IsFavorite(e.SourceRef) : ReskinFavorites.Recent.Contains(e.SourceRef);
        }
        if (_mode != PickMode.Icon)
            return true;
        if (ReskinItConfig.SameTypeOnly || _filter == FilterSameType)
            return e.Category == sameType;
        return _filter == FilterAll || e.Category.ToString() == _filter;
    }

    void RefreshSelectionOutline()
    {
        foreach (var cell in _cells)
        {
            var selected = cell.Entry != null && (cell.Entry == _pendingIcon || cell.Entry == _pendingModel);
            cell.Root.Border(selected ? UkTheme.Accent : UkTheme.LineSoft, selected ? 2f : 1f);
        }
    }

    void ShowCountLine()
    {
        var scope = _mode != PickMode.Icon
            ? " (models that fit this slot)"
            : _filter == FilterSameType || ReskinItConfig.SameTypeOnly
                ? $" ({IconCatalog.CategoryOf(_item).ToString().ToLowerInvariant()})"
                : "";
        _hoverLine.text = _unlockedCount == _visibleCount
            ? $"{_visibleCount} looks{scope}"
            : $"{_unlockedCount} / {_visibleCount} unlocked{scope}";
    }

    string NameOf(IconCatalogEntry e)
    {
        if (_localizedNames.TryGetValue(e, out var cached))
            return cached;
        var name = Localization.instance?.Localize(e.NameToken) ?? e.NameToken;
        if (e.Variant > 0)
            name += $" ({e.Variant + 1})";
        _localizedNames[e] = name;
        return name;
    }

    static Sprite? OriginalIcon(ItemDrop.ItemData item)
    {
        var icons = item.m_shared?.m_icons;
        if (icons == null || icons.Length == 0)
            return null;
        return icons[Mathf.Clamp(item.m_variant, 0, icons.Length - 1)];
    }

    /// <summary>Puts a sprite (tinted) into a tile; null clears it.</summary>
    static void SetSprite(VisualElement element, Sprite? sprite, Color tint)
    {
        // A tile holds its image in its first child; a bare element is the image itself.
        var image = element.childCount > 0 && element[0].pickingMode == PickingMode.Ignore ? element[0] : element;
        if (sprite == null)
        {
            image.style.backgroundImage = StyleKeyword.None;
            return;
        }

        image.style.backgroundImage = new StyleBackground(sprite);
        image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
        image.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Center);
        image.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Center);
        image.style.unityBackgroundImageTintColor = tint;
    }

    // ── Grid cells ──────────────────────────────────────────────────────────

    Cell CreateCell()
    {
        var root = new VisualElement().Size(CellSize, CellSize).Fixed().Fill(SlotColor).Round(UkTheme.RadiusSmall).Border(UkTheme.LineSoft);
        root.style.marginRight = root.style.marginBottom = 4;
        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.style.flexGrow = 1;
        icon.style.marginLeft = icon.style.marginRight = icon.style.marginTop = icon.style.marginBottom = 5;
        root.Add(icon);

        var star = UkControls.Text("*", 18, UkTheme.Accent, wrap: false);
        star.pickingMode = PickingMode.Ignore;
        star.style.position = Position.Absolute;
        star.style.right = 3;
        star.style.top = 0;
        star.Show(false);
        root.Add(star);

        var cell = new Cell { Root = root, Icon = icon, Star = star };
        root.RegisterCallback<PointerDownEvent>(e =>
        {
            if (e.button != 1 || cell.Entry == null)
                return;
            ReskinFavorites.Toggle(cell.Entry.SourceRef);
            RefreshGrid();
            e.StopPropagation();
        });
        root.RegisterCallback<ClickEvent>(_ =>
        {
            if (cell.Entry == null)
                return;
            if (cell.Lock != null)
            {
                Say(cell.Lock);
                return;
            }

            Select(cell.Entry);
        });
        root.RegisterCallback<PointerEnterEvent>(_ =>
        {
            if (cell.Lock == null)
                root.style.backgroundColor = SlotHoverColor;
            if (cell.Entry != null)
                _hoverLine.text = cell.Lock == null ? NameOf(cell.Entry) : $"{NameOf(cell.Entry)}  <color=#c08060>{cell.Lock}</color>";
        });
        root.RegisterCallback<PointerLeaveEvent>(_ =>
        {
            root.style.backgroundColor = cell.Lock == null ? SlotColor : LockedSlotColor;
            ShowCountLine();
        });
        _scroll.contentContainer.Add(root);
        return cell;
    }

    sealed class Cell
    {
        public VisualElement Root = null!;
        public VisualElement Icon = null!;
        public IconCatalogEntry? Entry;
        public string? Lock;
        public Label Star = null!;
    }
}
