using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>One bonus or clause line in the contract panel: money in the display currency, or a percentage.</summary>
public sealed partial class AddonViewModel : ObservableObject
{
    private readonly ContractView _contract;
    private readonly ContractAddon _addon;
    private readonly Action<string> _status;
    private readonly Action _changed;
    private bool _loading = true;

    public string Label => _addon.Label;
    public string Suffix => _addon.Unit == AddonUnit.Percent ? "%" : _contract.CurrencySymbol;

    [ObservableProperty] private long _value;

    public AddonViewModel(ContractView contract, ContractAddon addon, Action<string> status, Action changed)
    {
        _contract = contract;
        _addon = addon;
        _status = status;
        _changed = changed;
        _value = addon.Unit == AddonUnit.Percent ? addon.Param : contract.ToDisplay(addon.Amount);
        _loading = false;
    }

    [RelayCommand]
    private void Remove()
    {
        try
        {
            _contract.RemoveAddon(_addon);
            _status($"{Label} removed. Undo puts it back. The game shows it after the next day passes or you reopen the screen.");
        }
        catch (Exception ex)
        {
            _status($"Could not remove {Label}: {ex.Message}");
        }
        _changed();
    }

    partial void OnValueChanged(long value)
    {
        if (_loading) return;
        try
        {
            _contract.SetAddon(_addon, value);
            _status($"{Label} set to {value:N0}{(_addon.Unit == AddonUnit.Percent ? "%" : " " + _contract.CurrencySymbol)}. The game shows it after the next day passes or you reopen the screen.");
        }
        catch (Exception ex)
        {
            _status($"Could not change {Label}: {ex.Message}");
        }
        _changed(); // show what was actually stored (clamped, rounded)
    }
}
