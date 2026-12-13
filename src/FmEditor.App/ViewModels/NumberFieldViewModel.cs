using CommunityToolkit.Mvvm.ComponentModel;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>An editable 16-bit number (CA, PA, reputation). Setting Value writes to the game immediately.</summary>
public sealed partial class NumberFieldViewModel : ObservableObject
{
    private readonly NumberField _field;
    private readonly Action<string> _reportError;
    private bool _refreshing, _syncing;
    private readonly FreezeSupport? _freeze;

    public string DisplayName => _field.Name;
    public int Min => _field.Min;
    public int Max => _field.Max;
    public string? Note { get; }

    [ObservableProperty] private int _value;

    public NumberFieldViewModel(NumberField field, Action<string> reportError, string? note = null, FreezeSupport? freeze = null)
    {
        _field = field;
        _reportError = reportError;
        Note = note;
        _freeze = freeze;
        Refresh();
    }

    public void Refresh()
    {
        _refreshing = true;
        try { Value = _field.Get(); }
        catch (Exception ex) { _reportError($"Could not read {DisplayName}: {ex.Message}"); }
        finally { _refreshing = false; SyncFrozen(); }
    }

    public bool CanFreeze => _freeze is not null;

    /// <summary>Names this field within its person for saved locks; set by the editor once all fields exist.</summary>
    public string FreezeKey { get; set; } = "";

    /// <summary>Locks this field at a remembered value (the next timer tick writes it if the game holds something else).</summary>
    public bool RestoreFrozen(byte[] value)
    {
        if (_freeze is null || value.Length != _field.Width) return false;
        _freeze.List.Restore(_freeze.Memory, _field.Address, value, FreezeKey, _freeze.IsCurrent, _freeze.Owner);
        SyncFrozen();
        return true;
    }

    /// <summary>True while the value is locked: the editor puts it back whenever the game changes it.</summary>
    [ObservableProperty] private bool _frozen;

    partial void OnFrozenChanged(bool value)
    {
        if (_syncing || _freeze is null) return;
        try
        {
            if (value) _freeze.List.Freeze(_freeze.Memory, _field.Address, _field.Width, FreezeKey, _freeze.IsCurrent, _freeze.Owner);
            else _freeze.List.Unfreeze(_field.Address);
        }
        catch (Exception ex)
        {
            _reportError($"Could not freeze {DisplayName}: {ex.Message}");
            SyncFrozen();
        }
    }

    public void SyncFrozen()
    {
        _syncing = true;
        try { Frozen = _freeze?.List.IsFrozen(_field.Address) == true; }
        finally { _syncing = false; }
    }

    partial void OnValueChanged(int value)
    {
        if (_refreshing) return;
        try
        {
            _field.Set(value);
            int stored = _field.Get();
            if (stored != value) { _refreshing = true; Value = stored; _refreshing = false; } // show the clamped value
        }
        catch (Exception ex)
        {
            _reportError($"Could not write {DisplayName}: {ex.Message}");
        }
    }
}
