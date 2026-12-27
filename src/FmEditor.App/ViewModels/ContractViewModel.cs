using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>A kind of clause that can be added.</summary>
public sealed record ClauseChoice(AddonType Type, string Label) { public override string ToString() => Label; }

/// <summary>Where a new clause goes: a free slot (<see cref="Replace"/> is null) or the place of an existing entry.</summary>
public sealed record SlotChoice(ContractAddon? Replace, string Label) { public override string ToString() => Label; }

/// <summary>The contract panel in both editors: weekly wage (in the club's currency) and expiry date.</summary>
public sealed partial class ContractViewModel : ObservableObject
{
    private static readonly string[] DateFormats = ["d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd"];
    private readonly ContractView _contract;
    private readonly Action<string> _status;
    private bool _refreshing;

    public string Symbol => _contract.CurrencySymbol;

    public string Note =>
        $"Wage is per week in {_contract.CurrencyName} ({_contract.CurrencySymbol}); the game stores £{_contract.BaseWage:N0} " +
        $"and FM rounds the wage it displays (233 shows as 230), " +
        $"converting at ×{_contract.Rate:0.###}. Dates are dd/mm/yyyy.";

    [ObservableProperty] private int _wage;
    [ObservableProperty] private string _expiry = "";

    /// <summary>FM's "leaving at end of contract" status.</summary>
    [ObservableProperty] private bool _leavingAtEnd;
    public bool CanEditLeaving => _contract.CanEditLeaving;

    // Adding a clause: what, how much, and which slot it takes.
    [ObservableProperty] private IReadOnlyList<ClauseChoice> _clauseChoices = [];
    [ObservableProperty] private ClauseChoice? _selectedClause;
    [ObservableProperty] private IReadOnlyList<SlotChoice> _slotChoices = [];
    [ObservableProperty] private SlotChoice? _selectedSlot;
    [ObservableProperty] private long _newClauseValue;
    public bool CanAddClause => ClauseChoices.Count > 0 && SlotChoices.Count > 0;
    public bool CannotAddClause => !CanAddClause;
    public string SlotLabel => _contract.FreeAddonSlots > 0 ? "Goes in" : "No free slot, so it replaces";

    /// <summary>Bonuses and clauses (appearance fee, wage rise, relegation drop...); empty when the contract has none.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AddonViewModel> Addons { get; } = [];
    public bool HasAddons => Addons.Count > 0;

    /// <summary>Release clauses stay in the main panel; the other bonuses are behind the Experimental setting.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AddonViewModel> ReleaseClauses { get; } = [];

    private ContractViewModel(ContractView contract, Action<string> status)
    {
        _contract = contract;
        _status = status;
        Refresh();
    }

    /// <summary>Returns null (so the panel stays hidden) when the person has no standard contract.</summary>
    public static ContractViewModel? TryCreate(ContractView? contract, Action<string> status) =>
        contract is null ? null : new ContractViewModel(contract, status);

    public void Refresh()
    {
        _refreshing = true;
        try
        {
            Wage = _contract.Wage;
            Expiry = _contract.Expiry?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";
            Addons.Clear();
            ReleaseClauses.Clear();
            LeavingAtEnd = _contract.LeavingAtEnd;
            RefreshChoices();
            foreach (var addon in _contract.AllAddons.Where(a => a.Unit != AddonUnit.Unknown))
            {
                var row = new AddonViewModel(_contract, addon, _status, Refresh);
                if (addon.IsFeeClause) ReleaseClauses.Add(row);
                else Addons.Add(row);
            }
            OnPropertyChanged(nameof(HasAddons));
            OnPropertyChanged(nameof(Note));
        }
        catch (Exception ex)
        {
            _status($"Could not read the contract: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshChoices()
    {
        var all = _contract.AllAddons;
        var clause = SelectedClause?.Type;
        ClauseChoices = ContractAddon.Addable.Where(t => all.All(a => a.Type != t))
            .Select(t => new ClauseChoice(t, new ContractAddon(0, t, 0, 0).Label)).ToList();
        SelectedClause = ClauseChoices.FirstOrDefault(c => c.Type == clause) ?? ClauseChoices.FirstOrDefault();

        var slots = new List<SlotChoice>();
        if (_contract.FreeAddonSlots > 0) slots.Add(new(null, "a free slot"));
        slots.AddRange(all.Select(a => new SlotChoice(a, a.Unit switch
        {
            AddonUnit.Money => $"{a.Label}: {Symbol}{_contract.ToDisplay(a.Amount):N0}",
            AddonUnit.Percent => $"{a.Label}: {a.Param}",
            _ => a.Label,
        })));
        SlotChoices = slots;
        // Never preselect an entry that would be lost: the user picks what to give up.
        SelectedSlot = slots.FirstOrDefault(s => s.Replace is null);
        OnPropertyChanged(nameof(CanAddClause));
        OnPropertyChanged(nameof(CannotAddClause));
        OnPropertyChanged(nameof(SlotLabel));
    }

    [RelayCommand]
    private void AddClause()
    {
        if (SelectedClause is not { } clause) return;
        if (SelectedSlot is not { } slot)
        {
            _status("This contract has no free slot. Choose which clause the new one takes the place of.");
            return;
        }
        if (NewClauseValue <= 0)
        {
            _status($"Type a value for the {clause.Label.ToLowerInvariant()} first.");
            return;
        }
        try
        {
            _contract.AddAddon(clause.Type, NewClauseValue, slot.Replace);
            _status($"{clause.Label} added{(slot.Replace is { } r ? $" in place of: {r.Label}" : "")}. The game shows it after the next day passes or you reopen the screen.");
            NewClauseValue = 0;
        }
        catch (Exception ex)
        {
            _status($"Could not add the clause: {ex.Message}");
        }
        Refresh();
    }

    partial void OnLeavingAtEndChanged(bool value)
    {
        if (_refreshing) return;
        try
        {
            _contract.LeavingAtEnd = value;
            _status(value
                ? "Set to leave at the end of the contract."
                : "No longer set to leave at the end of the contract. Renew it in the game or move the expiry date, or it still runs out.");
        }
        catch (Exception ex)
        {
            _status($"Could not change the leaving status: {ex.Message}");
        }
        Refresh();
    }

    partial void OnWageChanged(int value)
    {
        if (_refreshing) return;
        try
        {
            _contract.Wage = value;
            Refresh(); // show what was actually stored (clamped, rounded)
        }
        catch (Exception ex)
        {
            _status($"Could not write the wage: {ex.Message}");
        }
    }

    partial void OnExpiryChanged(string value)
    {
        if (_refreshing) return;
        if (DateOnly.TryParseExact(value.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date.Year is >= 1950 and <= 2100)
        {
            try { _contract.SetExpiry(date); }
            catch (Exception ex) { _status($"Could not write the expiry date: {ex.Message}"); }
        }
        else
        {
            _status($"\"{value}\" isn't a date. Use dd/mm/yyyy, e.g. 30/06/2030.");
        }
        Refresh();
    }

    [RelayCommand]
    private void ExtendYear()
    {
        try
        {
            if (_contract.Expiry is not { } expiry) { _status("This contract has no expiry date to extend."); return; }
            _contract.SetExpiry(expiry.AddYears(1));
            Refresh();
            _status($"Contract extended by a year, now expires {_contract.Expiry:dd/MM/yyyy}.");
        }
        catch (Exception ex)
        {
            _status($"Could not extend the contract: {ex.Message}");
        }
    }

    [RelayCommand]
    private void DoubleWage()
    {
        try
        {
            _contract.Wage = Math.Max(1, _contract.Wage) * 2;
            Refresh();
            _status($"Wage doubled to {Symbol}{Wage:N0} per week.");
        }
        catch (Exception ex)
        {
            _status($"Could not write the wage: {ex.Message}");
        }
    }
}
