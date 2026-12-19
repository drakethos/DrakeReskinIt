using System;
using DrakeModsLibs.UI.Toolkit;

namespace DrakesReskinIt.UI;

/// <summary>The look picker the plugin talks to: the suite's UI Toolkit window (<see cref="ToolkitLookPicker"/>), built on first use.</summary>
internal sealed class LookPickerPanel
{
    ToolkitLookPicker? _toolkit;

    public bool IsOpen => _toolkit != null && _toolkit.IsOpen;

    public void Open(ItemDrop.ItemData item, Action? onClosed)
    {
        try
        {
            _toolkit ??= new ToolkitLookPicker();
            _toolkit.Open(item, onClosed);
        }
        catch (Exception ex)
        {
            DrakeUiMode.ReportFailure(ex);
        }
    }

    /// <summary>User closed (button / Escape / inventory closed): fires onClosed so the tab host releases.</summary>
    public void Close() => _toolkit?.Close();

    /// <summary>Tab host switched away: hide without notifying.</summary>
    public void CloseSilent() => _toolkit?.CloseSilent();

    /// <summary>Per-frame guard from the plugin.</summary>
    public void Tick() => _toolkit?.Tick();
}
