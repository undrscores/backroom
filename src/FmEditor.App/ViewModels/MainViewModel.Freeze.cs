using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>
/// Locked values: a timer puts back anything the game changes, until the person is unfrozen. The locks are kept in the
/// settings and put back the next time the same person (ID and name) is found.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private int _frozenCount;
    [ObservableProperty] private int _waitingCount;
    public bool HasFrozen => FrozenCount > 0 || WaitingCount > 0;
    public string FrozenText => (FrozenCount == 1 ? "1 value frozen" : $"{FrozenCount:N0} values frozen") + (WaitingCount > 0 ? $" (+{WaitingCount:N0} waiting)" : "");

    partial void OnWaitingCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasFrozen));
        OnPropertyChanged(nameof(FrozenText));
    }

    /// <summary>True once the saved locks have been put back; until then nothing is written to the settings, so they cannot be lost.</summary>
    private bool _freezesRestored;
    private int _savedFreezeVersion;
    /// <summary>Saved locks whose person was not found (another save, or the object moved). Kept for later.</summary>
    private readonly List<SavedFreeze> _pendingFreezes = [];

    partial void OnFrozenCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasFrozen));
        OnPropertyChanged(nameof(FrozenText));
    }

    private static string PlayerOwner(PlayerRow row) => "P:" + UserSettings.Key(row.PersonId, row.Name);
    private static string StaffOwner(StaffRow row) => "S:" + UserSettings.Key(row.PersonId, row.Name);

    private FreezeSupport? FreezeFor(string owner, Func<bool> isCurrent) =>
        _session is { } s ? new FreezeSupport(s.Freezes, s.Process, isCurrent, owner) : null;

    /// <summary>
    /// Puts the saved locks back on the people they belong to. Returns how many were restored; the rest wait in
    /// <see cref="_pendingFreezes"/> in case that person shows up in another save.
    /// </summary>
    private int RestoreFreezes(GameSession session, bool canWrite)
    {
        _pendingFreezes.Clear();
        _freezesRestored = false;
        if (!canWrite) return 0; // a read-only attach must neither write nor touch the saved list

        var players = new Dictionary<string, PlayerRow>();
        foreach (var r in _allPlayers) players.TryAdd(PlayerOwner(r), r);
        var staff = new Dictionary<string, StaffRow>();
        foreach (var r in _allStaff) staff.TryAdd(StaffOwner(r), r);

        int restored = 0;
        foreach (var group in Settings.Freezes.GroupBy(f => f.Owner))
        {
            Func<string, byte[], bool>? restore = null;
            try
            {
                if (players.TryGetValue(group.Key, out var p))
                {
                    var editor = new PlayerEditorViewModel(p.Summary, _originals, msg => Status = msg, _roles, FreezeFor(group.Key, () => p.Summary.Player.IsCurrent));
                    restore = editor.RestoreFreeze;
                }
                else if (staff.TryGetValue(group.Key, out var s))
                {
                    var editor = new StaffEditorViewModel(s.Summary, _originals, t => Status = t, FreezeFor(group.Key, () => s.Summary.Staff.IsCurrent));
                    restore = editor.RestoreFreeze;
                }
            }
            catch (Exception)
            {
                restore = null;
            }

            foreach (var f in group)
            {
                if (restore is not null && restore(f.Key, f.Value)) restored++;
                else _pendingFreezes.Add(f);
            }
        }

        _freezesRestored = true;
        _savedFreezeVersion = session.Freezes.Version;
        FrozenCount = session.Freezes.Count;
        WaitingCount = _pendingFreezes.Count;
        return restored;
    }

    private void SaveFreezes(GameSession session)
    {
        var live = session.Freezes.Saved();
        var keep = _pendingFreezes.Where(p => !live.Any(l => l.Owner == p.Owner && l.Key == p.Key));
        Settings.Freezes = [.. live, .. keep];
        _savedFreezeVersion = session.Freezes.Version;
        SaveSettings();
    }

    private void SaveFreezeState(SavedFreeze? removedWaiting = null, bool clearAll = false)
    {
        if (_session is { } session)
        {
            if (_freezesRestored) SaveFreezes(session);
            return;
        }

        if (clearAll) Settings.Freezes.Clear();
        else if (removedWaiting is not null)
            Settings.Freezes.RemoveAll(f => f.Owner == removedWaiting.Owner && f.Key == removedWaiting.Key);
        SaveSettings();
    }

    /// <summary>Called on a short timer. Cheap: it only touches the values that are locked.</summary>
    public void EnforceFreezes()
    {
        var session = _session;
        if (session is null)
        {
            FrozenCount = 0;
            WaitingCount = 0;
            return;
        }
        try
        {
            session.Freezes.Enforce(session.Process);
            if (_freezesRestored)
            {
                var lost = session.Freezes.TakeLost();
                _pendingFreezes.AddRange(lost);
                if (lost.Count > 0 || session.Freezes.Version != _savedFreezeVersion) SaveFreezes(session);
            }
        }
        catch (Exception ex)
        {
            Status = $"Could not keep values frozen: {ex.Message}";
        }
        FrozenCount = session.Freezes.Count;
        WaitingCount = _pendingFreezes.Count;
    }

    /// <summary>Every lock, including the ones waiting for a person who is not in this save.</summary>
    public IReadOnlyList<FrozenItem> ListFrozen()
    {
        var live = _session?.Freezes.Saved() ?? [];
        return [.. live.Select(f => new FrozenItem(f, false)), .. _pendingFreezes.Select(f => new FrozenItem(f, true))
            .OrderBy(i => i.Person, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Field)];
    }

    public void Unfreeze(FrozenItem item)
    {
        bool removedWaiting = false;
        if (item.Waiting) removedWaiting = _pendingFreezes.RemoveAll(p => p.Owner == item.Lock.Owner && p.Key == item.Lock.Key) > 0;
        else _session?.Freezes.Unfreeze(item.Lock.Owner, item.Lock.Key);
        if (removedWaiting) SaveFreezeState(item.Lock);
        EnforceFreezes();
        // Show the real lock state on the person who is open.
        Editor = Mode switch
        {
            ViewMode.Staff => SelectedStaff is null ? null : OpenStaff(SelectedStaff),
            ViewMode.Clubs => Editor,
            _ => SelectedPlayer is null ? null : OpenPlayer(SelectedPlayer),
        };
    }

    [RelayCommand]
    private void UnfreezeEverything()
    {
        _session?.Freezes.Clear();
        _pendingFreezes.Clear();
        SaveFreezeState(clearAll: true);
        FrozenCount = 0;
        WaitingCount = 0;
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

/// <summary>One line of the frozen-values window.</summary>
public sealed record FrozenItem(SavedFreeze Lock, bool Waiting)
{
    /// <summary>"P:12|Jane Smith" -> "Jane Smith".</summary>
    public string Person => Lock.Owner[(Lock.Owner.IndexOf('|') + 1)..];
    public string Kind => Lock.Owner.StartsWith("S:") ? "Staff" : "Player";

    /// <summary>"Mental/Determination" -> "Mental · Determination"; "#/Current ability" -> "Current ability".</summary>
    public string Field => Lock.Key.StartsWith("#/") ? Lock.Key[2..] : Lock.Key.Replace("/", " · ");

    public string State => Waiting ? "Waiting: not in this save" : "Active";
}
