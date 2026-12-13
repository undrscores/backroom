using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FmEditor.App.ViewModels;

/// <summary>Locked values: a timer puts back anything the game changes, until the person is unfrozen or another save is loaded.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private int _frozenCount;
    public bool HasFrozen => FrozenCount > 0;
    public string FrozenText => FrozenCount == 1 ? "1 value frozen" : $"{FrozenCount:N0} values frozen";

    partial void OnFrozenCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasFrozen));
        OnPropertyChanged(nameof(FrozenText));
    }

    private FreezeSupport? FreezeFor(Func<bool> isCurrent) =>
        _session is { } s ? new FreezeSupport(s.Freezes, s.Process, isCurrent) : null;

    /// <summary>Called on a short timer. Cheap: it only touches the values that are locked.</summary>
    public void EnforceFreezes()
    {
        var session = _session;
        if (session is null)
        {
            FrozenCount = 0;
            return;
        }
        try
        {
            session.Freezes.Enforce(session.Process);
        }
        catch (Exception ex)
        {
            Status = $"Could not keep values frozen: {ex.Message}";
        }
        FrozenCount = session.Freezes.Count;
    }

    [RelayCommand]
    private void UnfreezeEverything()
    {
        _session?.Freezes.Clear();
        FrozenCount = 0;
        // Reopen the editor so every lock box shows its real state.
        Editor = Mode switch
        {
            ViewMode.Staff => SelectedStaff is null ? null : OpenStaff(SelectedStaff),
            ViewMode.Clubs => Editor,
            _ => SelectedPlayer is null ? null : OpenPlayer(SelectedPlayer),
        };
        Status = "Everything unfrozen.";
    }
}
