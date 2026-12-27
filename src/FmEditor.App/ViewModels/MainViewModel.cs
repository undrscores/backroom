using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;
using Microsoft.Win32;

namespace FmEditor.App.ViewModels;

/// <summary>One row in the player list (a read-once summary, so sorting and filtering are instant).</summary>
public sealed record PlayerRow(PlayerSummary Summary, int? Age)
{
    public string Name => Summary.Name;
    public string Club => Summary.Club;
    public string Nation => Summary.Nation;
    public string Sex => Gender.Label(Summary.IsFemale);
    public string Positions => Summary.BestPositions;
    public int CA => Summary.CurrentAbility;
    public int PA => Summary.PotentialAbility;
    /// <summary>Weekly wage in the chosen currency (pounds if none), so leagues sort and compare.</summary>
    public int Wage => (int)Math.Round(Summary.WageBase * (CurrencyInfo.Preferred?.Rate ?? 1));
    public string WageText
    {
        get
        {
            string symbol = (CurrencyInfo.Preferred ?? CurrencyInfo.Base).Symbol;
            return Wage == 0 ? "" : $"{symbol}{(symbol.Length > 1 ? " " : "")}{Wage:N0}";
        }
    }
    public string Expires => Summary.ContractExpiry?.ToString("MM/yyyy") ?? "";

    /// <summary>The role this player suits best (among positions they can play) and its 0–100 rating. Computed once.</summary>
    public string BestRoleName { get; init; } = "";
    public double BestRoleScore { get; init; }

    /// <summary>What the list shows right now: the chosen role, or the best role when none is chosen. Set by the filter.</summary>
    public string RoleName { get; set; } = "";
    public double RoleScore { get; set; }
    public int PersonId => Summary.PersonId;
    public ShortlistMark Mark { get; } = new();
    /// <summary>Name, club and nation folded for accent-insensitive search.</summary>
    public string SearchKey { get; init; } = "";
}

public sealed record StaffRow(StaffSummary Summary, int? Age)
{
    public string Name => Summary.Name;
    public string Nation => Summary.Nation;
    public string Sex => Gender.Label(Summary.IsFemale);
    public string Club => Summary.Club;
    public int PersonId => Summary.PersonId;
    public ShortlistMark Mark { get; } = new();
    /// <summary>Name, club and nation folded for accent-insensitive search.</summary>
    public string SearchKey { get; init; } = "";
}

public sealed record ClubRow(ClubSummary Summary)
{
    public string Name => Summary.Name;
    public string Nation => Summary.Nation;
    /// <summary>Balance in the club's own currency (what FM shows).</summary>
    public long Balance => Summary.Balance;
    public string Currency => Summary.Shown.Symbol;
    public int Reputation => Summary.Reputation;
    public string SearchKey { get; } = TextSearch.Fold($"{Summary.Name}\n{Summary.Nation}");
}

public enum ViewMode { Players, Staff, Clubs }

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public const string AnyPosition = "Any position";
    public const string BestRoleOption = "Best role";
    public const string AnyGender = "Any gender";
    public const string WomenOnly = "Women";
    public const string MenOnly = "Men";
    public IReadOnlyList<string> GenderOptions { get; } = [AnyGender, WomenOnly, MenOnly];

    private GameSession? _session;
    private GameLayout? _layout;
    private List<PlayerRow> _allPlayers = [];
    private List<StaffRow> _allStaff = [];
    private List<ClubRow> _allClubs = [];
    private readonly OriginalStore _originals = new();

    [ObservableProperty] private string _status = "Not connected to FM27 yet.";
    [ObservableProperty] private bool _isBusy;

    [ObservableProperty] private ViewMode _mode = ViewMode.Players;
    public bool IsPlayersMode => Mode == ViewMode.Players;
    public bool IsStaffMode => Mode == ViewMode.Staff;
    public bool IsClubsMode => Mode == ViewMode.Clubs;
    public bool CanExport => true;
    public bool CanShortlist => Mode != ViewMode.Clubs;
    public string SearchLabel => IsClubsMode ? "Search name or nation" : "Search name, club or nation";

    [ObservableProperty] private IReadOnlyList<PlayerRow> _players = [];
    [ObservableProperty] private PlayerRow? _selectedPlayer;
    [ObservableProperty] private IReadOnlyList<StaffRow> _staff = [];
    [ObservableProperty] private StaffRow? _selectedStaff;
    [ObservableProperty] private IReadOnlyList<ClubRow> _clubs = [];
    [ObservableProperty] private ClubRow? _selectedClub;

    /// <summary>A <see cref="PlayerEditorViewModel"/>, <see cref="StaffEditorViewModel"/> or <see cref="ClubEditorViewModel"/>.</summary>
    [ObservableProperty] private object? _editor;

    // Mass edit: one panel per mode, shown on demand.
    private MassEditViewModel? _massPlayers, _massStaff, _massClubs;
    [ObservableProperty] private bool _showMassEdit;
    public MassEditViewModel? MassEdit => Mode switch
    {
        ViewMode.Staff => _massStaff,
        ViewMode.Clubs => _massClubs,
        _ => _massPlayers,
    };

    [RelayCommand]
    private void ToggleMassEdit()
    {
        ShowMassEdit = !ShowMassEdit;
        MassEdit?.Refresh();
    }

    // Filters
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _position = AnyPosition;
    [ObservableProperty] private string _gender = AnyGender;
    [ObservableProperty] private string _minAge = "";
    [ObservableProperty] private string _maxAge = "";
    [ObservableProperty] private string _minCa = "";
    [ObservableProperty] private string _minPa = "";
    [ObservableProperty] private string _expiresBy = "";
    [ObservableProperty] private string _selectedRole = BestRoleOption;
    [ObservableProperty] private string _minRole = "";
    [ObservableProperty] private bool _requireFit = true;

    private IReadOnlyList<CompiledRole> _roles = [];
    public IReadOnlyList<string> RoleOptions { get; } = [BestRoleOption, .. RoleCatalog.Roles.Select(r => r.Name)];

    public IReadOnlyList<string> PositionOptions { get; private set; } = [AnyPosition];

    /// <summary>How many are shown, for the block at the top right.</summary>
    public string ListCount => (Mode switch { ViewMode.Staff => Staff.Count, ViewMode.Clubs => Clubs.Count, _ => Players.Count }).ToString("N0");
    public string ListNoun => Mode switch { ViewMode.Staff => "staff", ViewMode.Clubs => Clubs.Count == 1 ? "club" : "clubs", _ => Players.Count == 1 ? "player" : "players" };

    public string ListCountText
    {
        get
        {
            var (shown, all) = Counts;
            if (all == 0) return "";
            return $"{(shown == all ? "" : $"{shown:N0} of ")}{all:N0} {(Mode == ViewMode.Clubs ? "clubs" : Mode == ViewMode.Staff ? "staff" : "players")} · click a column header to sort";
        }
    }

    private (int Shown, int All) Counts => Mode switch
    {
        ViewMode.Staff => (Staff.Count, _allStaff.Count),
        ViewMode.Clubs => (Clubs.Count, _allClubs.Count),
        _ => (Players.Count, _allPlayers.Count),
    };

    /// <summary>What to do when the list is empty; blank when it isn't.</summary>
    public string ListHint => Counts switch
    {
        ({ } shown, _) when shown > 0 => "",
        _ when _session is null => AutoAttach ? "Start FM27 and load a save. Backroom connects by itself." : "Start FM27, load a save, then click Attach to FM27.",
        (_, 0) => "Still loading…",
        _ => $"No {(Mode == ViewMode.Clubs ? "clubs" : Mode == ViewMode.Staff ? "staff" : "players")} match. Press Esc to clear the search and filters.",
    };

    public string EditorHint => _session is null ? "" : Mode switch
    {
        ViewMode.Staff => "Select a staff member to edit.",
        ViewMode.Clubs => "Select a club to edit.",
        _ => "Select a player to edit.",
    };

    public string AttachLabel => _session is null ? "Attach to FM27" : "Attach again";

    private void NotifyListState()
    {
        OnPropertyChanged(nameof(ListCountText));
        OnPropertyChanged(nameof(ListCount));
        OnPropertyChanged(nameof(ListNoun));
        OnPropertyChanged(nameof(ListHint));
        OnPropertyChanged(nameof(EditorHint));
        OnPropertyChanged(nameof(AttachLabel));
    }

    /// <summary>The save's date, estimated at attach and editable; ages are worked out against it.</summary>
    private DateOnly _gameDate = DateOnly.FromDateTime(DateTime.Today);
    [ObservableProperty] private string _gameDateText = "";

    [RelayCommand]
    private Task Attach() => AttachAsync(quiet: false);

    /// <param name="quiet">True for auto-attach: wait silently until a save has finished loading.</param>
    private async Task AttachAsync(bool quiet)
    {
        if (IsBusy) return;
        IsBusy = true;
        GameSession? opened = null; // disposed below if the attach fails before it becomes the live session
        try
        {
            Detach();
            if (!quiet) Status = "Attaching to FM27...";
            var sw = Stopwatch.StartNew();

            var layoutFile = GameLayout.FindLayoutFile()
                ?? throw new InvalidOperationException("No layouts/fm27-*.json found next to the app.");
            var layout = GameLayout.Load(layoutFile);
            var roles = RoleCatalog.Compile(layout);

            var (session, scan, players, date) = await Task.Run(() =>
            {
                var s = GameSession.Attach(layout);
                var found = s.ScanAll();
                // While a save is loading the player count is still moving; auto-attach waits for it to settle.
                if (quiet)
                {
                    int first = found.Players.Count;
                    Thread.Sleep(4000);
                    found = s.ScanAll();
                    if (first == 0 || found.Players.Count != first)
                    {
                        s.Dispose();
                        throw new InvalidOperationException("load a save in FM27");
                    }
                }
                var summaries = PlayerIndex.Build(s.Process, layout, found.Players, s.VtableOf(layout.Contract.ClassName!) ?? 0);
                var today = GameDate.Estimate(summaries.Select(x => x.ContractSigned)) ?? DateOnly.FromDateTime(DateTime.Today);
                var rows = summaries.Select(x => MakeRow(x, roles, today)).OrderByDescending(r => r.CA).ToList();
                return (s, found, rows, today);
            });

            opened = session;

            // Offsets are per game version: editing with the wrong ones could corrupt the save.
            bool readOnly = session.IsBuildMismatch && !MessageWindow.Ask(
                $"This FM27 is version {session.GameBuild}, but the editor's memory layout was made for {layout.Build}. " +
                "Editing may write to the wrong places.\n\nAllow editing anyway? Choose No to look without changing anything.",
                "Different game version", noIsDefault: true);
            if (readOnly)
            {
                session.Dispose();
                opened = null;
                session = GameSession.Attach(layout, write: false);
                opened = session;
                // Player objects hold the handle they were found with, so find them again on the read-only one.
                scan = session.ScanAll();
                players = PlayerIndex.Build(session.Process, layout, scan.Players, session.VtableOf(layout.Contract.ClassName!) ?? 0)
                    .Select(x => MakeRow(x, roles, date)).OrderByDescending(r => r.CA).ToList();
            }

            _gameDate = date;
            GameDateText = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            // Before the lists are built, so every wage and balance comes out in the remembered currency.
            LoadCurrencies(scan.Currencies);

            _session = session;
            _layout = layout;
            _roles = roles;
            _allPlayers = players;
            var position = Position ?? AnyPosition;
            PositionOptions = [AnyPosition, .. layout.Positions.Fields.OrderBy(kv => kv.Value).Select(kv => kv.Key)];
            OnPropertyChanged(nameof(PositionOptions));
            Position = PositionOptions.Contains(position) ? position : AnyPosition;
            LoadClubNames();
            MarkShortlisted();
            ApplyFilter();
            Status = $"Attached to FM27{(session.GameBuild is { } build ? " " + build : "")}. {players.Count:N0} players loaded in {sw.Elapsed.TotalSeconds:N1}s. Loading staff...";

            // Staff load in the background so the player list is usable straight away.
            var clubsTask = Task.Run(() => ClubIndex.Build(session.Process, layout, scan.Clubs, session.VtableOf(layout.ClubFinance.ClassName!) ?? 0)
                .Select(x => new ClubRow(x))
                .OrderByDescending(r => r.Summary.BaseBalance)
                .ToList());
            var staff = await Task.Run(() => StaffIndex.Build(session.Process, layout, scan.Staff, session.VtableOf(layout.Contract.ClassName!) ?? 0)
                .Select(x => new StaffRow(x, x.AgeOn(_gameDate)) { SearchKey = TextSearch.Fold($"{x.Name}\n{x.Club}\n{x.Nation}") })
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList());
            if (_session != session) return; // re-attached meanwhile
            _allStaff = staff;
            int refrozen = RestoreFreezes(session, !readOnly);
            MarkShortlisted();

            var clubs = await clubsTask;
            if (_session != session) return;
            _allClubs = clubs;
            CreateMassEditors();
            ApplyFilter();
            Status = $"Attached to FM27{(readOnly ? " read-only" : "")}{(session.GameBuild is { } version ? " " + version : "")}. {players.Count:N0} players, {staff.Count:N0} staff and {clubs.Count:N0} clubs loaded in {sw.Elapsed.TotalSeconds:N1}s.{(refrozen > 0 ? $" {refrozen} frozen values put back." : "")}";
        }
        catch (Exception ex)
        {
            if (opened is not null && _session != opened) opened.Dispose();
            if (_session is not null)
                Status = $"Attached, but the staff or club lists could not be read: {ex.Message}. Click Attach to try again.";
            else
                Status = quiet ? $"Waiting for FM27: {ex.Message}" : $"Attach failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>A corrected in-game date re-ages everyone.</summary>
    partial void OnGameDateTextChanged(string value)
    {
        if (!DateOnly.TryParseExact(value.Trim(), ["d/M/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            Status = $"\"{value}\" isn't a date. Use dd/mm/yyyy.";
            return;
        }
        if (date == _gameDate) return;

        _gameDate = date;
        _allPlayers = _allPlayers.Select(r => r with { Age = r.Summary.AgeOn(date) }).ToList();
        _allStaff = _allStaff.Select(r => r with { Age = r.Summary.AgeOn(date) }).ToList();
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnPositionChanged(string value) => ApplyFilter();
    partial void OnGenderChanged(string value) => ApplyFilter();
    partial void OnMinAgeChanged(string value) => ApplyFilter();
    partial void OnMaxAgeChanged(string value) => ApplyFilter();
    partial void OnMinCaChanged(string value) => ApplyFilter();
    partial void OnMinPaChanged(string value) => ApplyFilter();
    partial void OnExpiresByChanged(string value) => ApplyFilter();
    partial void OnSelectedRoleChanged(string value)
    {
        Settings.Sorting.Remove("Players"); // choosing a role ranks by it, not by the last column clicked
        ApplyFilter();
    }
    partial void OnMinRoleChanged(string value) => ApplyFilter();
    partial void OnRequireFitChanged(bool value) => ApplyFilter();

    partial void OnModeChanged(ViewMode value)
    {
        ApplyFilter(); // the list for this tab is only built when it is shown
        Editor = value switch
        {
            ViewMode.Staff => SelectedStaff is null ? null : OpenStaff(SelectedStaff),
            ViewMode.Clubs => SelectedClub is null ? null : OpenClub(SelectedClub),
            _ => SelectedPlayer is null ? null : OpenPlayer(SelectedPlayer),
        };
        OnPropertyChanged(nameof(IsPlayersMode));
        OnPropertyChanged(nameof(IsStaffMode));
        OnPropertyChanged(nameof(IsClubsMode));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanShortlist));
        OnPropertyChanged(nameof(ShortlistLabel));
        OnPropertyChanged(nameof(SearchLabel));
        NotifyListState();
        OnPropertyChanged(nameof(MassEdit));
        MassEdit?.Refresh();
    }

    /// <summary>
    /// Builds the three mass editors. Each acts on the list exactly as filtered on screen, remembers the originals so
    /// per-item Revert still works, and can undo the whole operation.
    /// </summary>
    private void CreateMassEditors()
    {
        var session = _session!;
        var layout = _layout!;

        _massPlayers = new MassEditViewModel(
            new MassEditor<Player>("players", MassFields.ForPlayers(layout),
                () => TargetPlayers.Select(r => r.Summary.Player).ToList(),
                MassFields.Snapshot, p => p.FullName,
                _originals.Remember),
            s => Status = s, () => ReloadAsync(ViewMode.Players), () => PlayerScope);

        _massStaff = new MassEditViewModel(
            new MassEditor<FmEditor.Game.Staff>("staff", MassFields.ForStaff(layout),
                () => TargetStaff.Select(r => r.Summary.Staff).ToList(),
                MassFields.Snapshot, s => s.FullName, _originals.Remember),
            s => Status = s, () => ReloadAsync(ViewMode.Staff), () => StaffScope);

        _massClubs = new MassEditViewModel(
            new MassEditor<ClubView>("clubs", MassFields.ForClubs(),
                () => Clubs.Select(r => ClubView.TryOpen(session.Journal, layout, r.Summary.Address)).OfType<ClubView>().ToList(),
                MassFields.Snapshot, c => c.Name, _originals.Remember),
            s => Status = s, () => ReloadAsync(ViewMode.Clubs));

        OnPropertyChanged(nameof(MassEdit));
    }

    /// <summary>Re-reads one list after a mass edit changed values the list shows, keeping the selection.</summary>
    private async Task ReloadAsync(ViewMode mode)
    {
        var session = _session;
        var layout = _layout;
        if (session is null || layout is null) return;

        switch (mode)
        {
            case ViewMode.Players:
            {
                nint? selected = SelectedPlayer?.Summary.Player.Address;
                var rows = await Task.Run(() => PlayerIndex.Build(session.Process, layout, session.FindPlayers(), session.VtableOf(layout.Contract.ClassName!) ?? 0)
                    .Select(x => MakeRow(x, _roles, _gameDate))
                    .OrderByDescending(r => r.CA)
                    .ToList());
                if (_session != session) return;
                _allPlayers = rows;
                MarkShortlisted();
                ApplyFilter();
                SelectedPlayer = selected is null ? null : Players.FirstOrDefault(r => r.Summary.Player.Address == selected);
                break;
            }
            case ViewMode.Clubs:
            {
                nint? selected = SelectedClub?.Summary.Address;
                var rows = await Task.Run(() => ClubIndex.Build(session.Process, layout, session.FindClubs(), session.VtableOf(layout.ClubFinance.ClassName!) ?? 0)
                    .Select(x => new ClubRow(x))
                    .OrderByDescending(r => r.Summary.BaseBalance)
                    .ToList());
                if (_session != session) return;
                _allClubs = rows;
                ApplyFilter();
                SelectedClub = selected is null ? null : Clubs.FirstOrDefault(r => r.Summary.Address == selected);
                break;
            }
            default:
                // Staff rows show nothing that a mass edit changes; just redraw the open editor.
                Editor = SelectedStaff is null ? null : OpenStaff(SelectedStaff);
                break;
        }
    }

    partial void OnSelectedPlayerChanged(PlayerRow? value)
    {
        if (IsPlayersMode) Editor = value is null ? null : OpenPlayer(value);
        OnPropertyChanged(nameof(ShortlistLabel));
        NotifyCompare();
    }

    partial void OnSelectedStaffChanged(StaffRow? value)
    {
        if (IsStaffMode) Editor = value is null ? null : OpenStaff(value);
        OnPropertyChanged(nameof(ShortlistLabel));
    }

    partial void OnSelectedClubChanged(ClubRow? value)
    {
        if (IsClubsMode) Editor = value is null ? null : OpenClub(value);
    }

    /// <summary>Builds a list row and works out the player's best role once, so filtering stays instant.</summary>
    private static PlayerRow MakeRow(PlayerSummary x, IReadOnlyList<CompiledRole> roles, DateOnly today)
    {
        var (role, score) = RoleCatalog.Best(roles, x.Attributes, x.Positions);
        return new PlayerRow(x, x.AgeOn(today))
        {
            BestRoleName = role.Name,
            BestRoleScore = score,
            RoleName = role.Name,
            RoleScore = score,
            SearchKey = TextSearch.Fold($"{x.Name}\n{x.Club}\n{x.Nation}"),
        };
    }

    private object? OpenPlayer(PlayerRow row) => Open(row.Name, () => new PlayerEditorViewModel(row.Summary, _originals, s => Status = s, _roles, FreezeFor(PlayerOwner(row), () => row.Summary.Player.IsCurrent)));
    private object? OpenStaff(StaffRow row) => Open(row.Name, () => new StaffEditorViewModel(row.Summary, _originals, s => Status = s, FreezeFor(StaffOwner(row), () => row.Summary.Staff.IsCurrent)));

    private object? OpenClub(ClubRow row) => Open(row.Name, () =>
    {
        var view = ClubView.TryOpen(_session!.Journal, _layout!, row.Summary.Address)
            ?? throw new InvalidOperationException("this club has no finance data");
        return new ClubEditorViewModel(view, _originals, s => Status = s);
    });

    private object? Open(string name, Func<object> create)
    {
        try
        {
            return create();
        }
        catch (Exception ex)
        {
            Status = $"Could not open {name}: {ex.Message}. If you loaded another save, click Attach again.";
            return null;
        }
    }

    [RelayCommand]
    private void Wonderkids()
    {
        Mode = ViewMode.Players;
        SearchText = "";
        Position = AnyPosition;
        MaxAge = "19";
        MinCa = "";
        MinPa = "150";
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _holdFilter++;
        SearchText = "";
        Position = AnyPosition;
        Gender = AnyGender;
        MinAge = MaxAge = MinCa = MinPa = ExpiresBy = MinRole = "";
        OnlyMyClub = ShortlistOnly = false;
        ClearAttributeFilters();
        SelectedRole = BestRoleOption;
        RequireFit = true;
        _holdFilter--;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_holdFilter > 0) return;
        var text = TextSearch.Fold(SearchText.Trim());
        var wanted = ActiveAttributeFilters();
        int? minAge = int.TryParse(MinAge, out var na) ? na : null;
        string myClub = OnlyMyClub ? Settings.MyClub : "";
        int? maxAge = int.TryParse(MaxAge, out var a) ? a : null;
        int? minCa = int.TryParse(MinCa, out var c) ? c : null;
        int? minPa = int.TryParse(MinPa, out var p) ? p : null;
        int? expiresBy = int.TryParse(ExpiresBy, out var eb) ? eb : null;
        int posIndex = Position is not null && _layout is not null && _layout.Positions.Fields.TryGetValue(Position, out var pi) ? pi : -1;

        var person = new PersonCriteria(text, myClub,
            Gender switch { WomenOnly => GenderFilter.Women, MenOnly => GenderFilter.Men, _ => GenderFilter.Any }, minAge, maxAge);
        var criteria = new PlayerCriteria(person, minCa, minPa, expiresBy, posIndex);

        // Role: "Best role" shows each player's own best role; a chosen role scores everyone for that role.
        double? minRole = double.TryParse(MinRole, NumberStyles.Float, CultureInfo.InvariantCulture, out var mr) ? mr : null;
        var role = SelectedRole == BestRoleOption ? null : _roles.FirstOrDefault(x => x.Name == SelectedRole);
        bool requireFit = RequireFit;
        bool RoleMatches(PlayerRow r)
        {
            if (role is null)
            {
                r.RoleName = r.BestRoleName;
                r.RoleScore = r.BestRoleScore;
                return minRole is null || r.RoleScore >= minRole;
            }
            double score = role.Rate(r.Summary.Attributes);
            r.RoleName = role.Name;
            r.RoleScore = score;
            return (!requireFit || role.Fit(r.Summary.Positions) >= RoleCatalog.MinimumFit)
                   && (minRole is null || score >= minRole);
        }

        // Only the list on screen is rebuilt; switching tabs filters the other one.
        if (Mode == ViewMode.Players)
        {
            var found = _allPlayers.Where(r =>
                    criteria.Matches(r.Summary, r.Age, r.SearchKey)
                    && (!ShortlistOnly || r.Mark.IsSet)
                    && (wanted.Count == 0 || (_layout is not null && AttributeFilter.Passes(wanted, r.Summary.Attributes, _layout.Attributes)))
                    && RoleMatches(r))
                .ToList();

            // When a specific role is chosen the point is to see who is best at it, so rank by that role.
            if (role is not null) found = found.OrderByDescending(r => r.RoleScore).ToList();
            Players = Sorted(found, "Players", PlayerKeys);
        }
        else if (Mode == ViewMode.Staff)
        {
            Staff = Sorted(_allStaff.Where(r =>
                    person.Matches(r.SearchKey, r.Club, r.Summary.IsFemale, r.Age)
                    && (!ShortlistOnly || r.Mark.IsSet))
                .ToList(), "Staff", StaffKeys);
        }
        else
        {
            var searchTerms = TextSearch.SplitTerms(text);
            Clubs = Sorted(_allClubs.Where(r => TextSearch.ContainsAllTerms(r.SearchKey, searchTerms)).ToList(), "Clubs", ClubKeys);
        }

        // The mass-edit panels describe "the list as filtered", so keep their previews in step.
        // Only the visible one: the clubs preview opens every club in memory, and the others refresh when you switch tabs.
        MassEdit?.Refresh();
        if (Mode == ViewMode.Players) RefreshSquadActions();

        NotifyListState();
    }

    private void Detach()
    {
        Editor = null;
        SelectedPlayer = null;
        SelectedStaff = null;
        SelectedClub = null;
        _session?.Dispose();
        _session = null;
        _originals.Clear();
        _freezesRestored = false;
        _allPlayers = [];
        _allStaff = [];
        _allClubs = [];
        _compareWith = null;
        Players = [];
        Staff = [];
        Clubs = [];
        _massPlayers = _massStaff = _massClubs = null;
        OnPropertyChanged(nameof(MassEdit));
        NotifyListState();
    }

    public void Dispose() => Detach();
}
