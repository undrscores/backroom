using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>One editable value (an attribute, position or personality trait). Setting Value writes to the game immediately.</summary>
public sealed partial class FieldViewModel : ObservableObject
{
    private readonly FieldGroup _group;
    private readonly Action<string> _reportError;
    private bool _refreshing, _syncing;
    private readonly FreezeSupport? _freeze;

    public string Name { get; }
    public string DisplayName { get; }

    [ObservableProperty] private int _value;
    [ObservableProperty] private byte _raw;

    /// <summary>Optional plain-English explanation shown in the tooltip (personality traits use this).</summary>
    public string? Description { get; }

    /// <summary>The hover text: the explanation (if any) and the exact number stored in the game.</summary>
    public string Tooltip => Description is null
        ? $"Stored value in memory: {Raw}"
        : $"{Description}{Environment.NewLine}Stored value in memory: {Raw}";

    partial void OnRawChanged(byte value) => OnPropertyChanged(nameof(Tooltip));

    public FieldViewModel(FieldGroup group, string name, Action<string> reportError, string? description = null, FreezeSupport? freeze = null)
    {
        _group = group;
        _reportError = reportError;
        Name = name;
        DisplayName = Humanize(name);
        Description = description;
        _freeze = freeze;
        Refresh();
    }

    public void Refresh()
    {
        _refreshing = true;
        try
        {
            Raw = _group.GetRaw(Name);
            Value = _group.ToDisplay(Raw);
        }
        catch (Exception ex)
        {
            _reportError($"Could not read {DisplayName}: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
            SyncFrozen();
        }
    }

    partial void OnValueChanged(int value)
    {
        if (_refreshing) return;
        try
        {
            // Skip the write if the slider only moved within the same displayed value.
            if (_group.ToDisplay(Raw) == value) return;
            _group.Set(Name, value);
            Raw = _group.GetRaw(Name);
            int stored = _group.ToDisplay(Raw);
            if (stored != value)
            {
                _refreshing = true;
                try { Value = stored; }
                finally { _refreshing = false; }
            }
        }
        catch (Exception ex)
        {
            _reportError($"Could not write {DisplayName}: {ex.Message}");
        }
    }

    // ---- Freezing ---------------------------------------------------------------------------------

    public bool CanFreeze => _freeze is not null;

    /// <summary>Names this field within its person for saved locks; set by the editor once all fields exist.</summary>
    public string FreezeKey { get; set; } = "";

    /// <summary>Locks this field at a remembered value (the next timer tick writes it if the game holds something else).</summary>
    public bool RestoreFrozen(byte[] value)
    {
        if (_freeze is null || value.Length != 1) return false;
        _freeze.List.Restore(_freeze.Memory, _group.AddressOf(Name), value, FreezeKey, _freeze.IsCurrent, _freeze.Owner);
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
            nint address = _group.AddressOf(Name);
            if (value) _freeze.List.Freeze(_freeze.Memory, address, 1, FreezeKey, _freeze.IsCurrent, _freeze.Owner);
            else _freeze.List.Unfreeze(address);
        }
        catch (Exception ex)
        {
            _reportError($"Could not freeze {DisplayName}: {ex.Message}");
            SyncFrozen();
        }
    }

    /// <summary>Shows the real lock state (after Unfreeze all, or when another person is opened).</summary>
    public void SyncFrozen()
    {
        _syncing = true;
        try { Frozen = _freeze?.List.IsFrozen(_group.AddressOf(Name)) == true; }
        finally { _syncing = false; }
    }

    /// <summary>"FreeKickTaking" -> "Free Kick Taking", "AMC" stays "AMC".</summary>
    private static string Humanize(string name) => NameFormat.Humanize(name);
}

/// <summary>A tab in the editor: a titled list of fields.</summary>
public sealed record FieldCategoryViewModel(string Title, IReadOnlyList<FieldViewModel> Fields)
{
    /// <summary>Tab name for screen readers and UI automation (otherwise they see the type name).</summary>
    public override string ToString() => Title;
}
