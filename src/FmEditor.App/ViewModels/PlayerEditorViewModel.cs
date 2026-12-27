using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>The right-hand editor for one player.</summary>
public sealed partial class PlayerEditorViewModel : ObservableObject
{
    // How the attributes are grouped on screen (shared with mass edit). Names must match layouts/*.json.
    public static readonly (string Title, string[] Names)[] AttributeTabs = PlayerFieldGroups.AttributeTabs;

    private static readonly string[] VisibleAttributeTabs = ["Technical", "Mental", "Physical"];

    private readonly Player _player;
    private readonly OriginalStore _originals;
    private readonly Action<string> _status;
    private readonly FreezeSupport? _freeze;

    public string FullName { get; }
    public string Details { get; }
    public IReadOnlyList<NumberFieldViewModel> Numbers { get; }
    public ContractViewModel? Contract { get; }
    public IReadOnlyList<FieldCategoryViewModel> Categories { get; }
    /// <summary>The tabs of the Attributes page: everything but personality, which has a page of its own.</summary>
    public IReadOnlyList<FieldCategoryViewModel> AttributeCategories { get; }
    public IReadOnlyList<FieldViewModel> PersonalityFields { get; }

    private static string _lastTab = "";
    private FieldCategoryViewModel _selectedTab;

    /// <summary>The open tab; the next person opens on the same one.</summary>
    public FieldCategoryViewModel? SelectedTab
    {
        get => _selectedTab;
        set
        {
            // While the panel switches to another person it briefly reports nothing, or that person's tabs.
            if (value is null || !AttributeCategories.Contains(value)) return;
            _selectedTab = value;
            _lastTab = value.Title;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private IReadOnlyList<InjuryViewModel> _injuries = [];

    private readonly IReadOnlyList<CompiledRole>? _roles;

    /// <summary>The roles this player suits best (position 12+), as an estimate from their live attributes.</summary>
    [ObservableProperty] private string _rolesText = "";

    public PlayerEditorViewModel(PlayerSummary summary, OriginalStore originals, Action<string> status, IReadOnlyList<CompiledRole>? roles = null, FreezeSupport? freeze = null)
    {
        _player = summary.Player;
        _originals = originals;
        _roles = roles;
        _freeze = freeze;
        _status = status;

        // Remember the untouched bytes the first time this player is opened, so Revert is exact.
        originals.Remember(_player);

        FullName = summary.Name;
        var parts = new[]
        {
            summary.Club.Length > 0 ? summary.Club : "No club",
            summary.Nation,
            summary.DateOfBirth is { } dob ? $"born {dob:d MMM yyyy}" : null,
            summary.BestPositions.Length > 0 ? summary.BestPositions : null,
            $"ID {summary.PersonId}",
        };
        Details = string.Join("  ·  ", parts.Where(p => !string.IsNullOrEmpty(p)));

        Contract = ContractViewModel.TryCreate(_player.Contract, status);
        UpdateInjuries();
        UpdateRoles();
        UpdatePersonality();

        Numbers =
        [
            new(_player.CurrentAbility, status, freeze: freeze),
            new(_player.PotentialAbility, status, freeze: freeze),
            new(_player.CurrentReputation, status, "Current and Home may be the wrong way round", freeze),
            new(_player.HomeReputation, status, "Current and Home may be the wrong way round", freeze),
            new(_player.WorldReputation, status, freeze: freeze),
            new(_player.Height, status, freeze: freeze),
            new(_player.Condition, status, "10,000 is full", freeze),
            new(_player.MatchSharpness, status, "10,000 is full", freeze),
            new(_player.Happiness, status, "16 or more showed as Delighted", freeze),
        ];

        var categories = AttributeTabs
            .Select(t => new FieldCategoryViewModel(t.Title, t.Names.Select(n => Field(_player.Attributes, n)).ToList()))
            .ToList();
        categories.Add(new FieldCategoryViewModel("Positions", _player.Positions.Names.Select(n => Field(_player.Positions, n)).ToList()));
        categories.Add(new FieldCategoryViewModel("Personality", _player.Personality.Names.Select(n => new FieldViewModel(_player.Personality, n, status, PersonalityPresets.Descriptions.GetValueOrDefault(n), freeze)).ToList()));
        Categories = categories;
        AttributeCategories = categories.Where(c => c.Title != "Personality").ToList();
        PersonalityFields = categories.First(c => c.Title == "Personality").Fields;
        _selectedTab = AttributeCategories.FirstOrDefault(c => c.Title == _lastTab) ?? AttributeCategories[0];
        FreezeKeys.Assign(Categories, Numbers);
    }

    private FieldViewModel Field(FieldGroup group, string name) => new(group, name, _status, freeze: _freeze);

    /// <summary>Re-scores every role from the player's live attributes and lists the best six they can play.</summary>
    private void UpdateRoles()
    {
        if (_roles is null) { RolesText = ""; return; }
        try
        {
            var attributes = _player.Attributes.ReadAll();
            var positions = _player.Positions.ReadAll();
            var best = _roles
                .Where(r => r.Fit(positions) >= RoleCatalog.MinimumFit)
                .Select(r => (r.Name, Score: r.Rate(attributes)))
                .OrderByDescending(x => x.Score)
                .Take(6)
                .Select(x => $"{x.Name} {x.Score:N0}%");
            string text = string.Join("  ·  ", best);
            RolesText = text.Length > 0 ? text : "No position rated 12+ for any role.";
        }
        catch (Exception)
        {
            RolesText = "";
        }
    }

    private void UpdateInjuries() =>
        Injuries = _player.Injuries.Select(i => new InjuryViewModel(i, FullName, _status)).ToList();

    private IEnumerable<FieldViewModel> Tab(string title) => Categories.First(c => c.Title == title).Fields;

    [RelayCommand]
    private void Refresh()
    {
        foreach (var n in Numbers) n.Refresh();
        Contract?.Refresh();
        UpdateInjuries();
        UpdateRoles();
        UpdatePersonality();
        foreach (var field in Categories.SelectMany(c => c.Fields)) field.Refresh();
    }

    [RelayCommand]
    private void Revert()
    {
        Try(() => _originals.Revert(_player.Address), $"Reverted {FullName} to how they were when first opened.");
    }


    // ---- Personality type ----------------------------------------------------------------------

    private const string NewgenSuffix = " (newgen)";

    /// <summary>The label the published rules give this player's numbers (FM computes the real one itself).</summary>
    [ObservableProperty] private string _personalityEstimate = "";

    public IReadOnlyList<string> PersonalityTypeNames { get; } =
        PersonalityTypes.All.Select(t => t.NewgenOnly ? t.Name + NewgenSuffix : t.Name).ToList();

    [ObservableProperty] private string _selectedPersonalityType = "Model Citizen";
    private bool _personalityChosen; // the box starts on the player's own label, then stays where the user puts it

    private void UpdatePersonality()
    {
        try
        {
            var all = PersonalityDesigner.EstimateAll(_player);
            if (!_personalityChosen && all.Count > 0) SelectedPersonalityType = all[0].NewgenOnly ? all[0].Name + NewgenSuffix : all[0].Name;
            _personalityChosen = true;
            PersonalityEstimate = all.Count == 0
                ? "no label matches"
                : all.Count == 1 ? all[0].Name : $"{all[0].Name} (also fits: {string.Join(", ", all.Skip(1).Take(3).Select(t => t.Name))})";
        }
        catch (Exception)
        {
            PersonalityEstimate = "";
        }
    }

    /// <summary>Sets the personality traits (and the Determination or Leadership the label needs) so FM shows the chosen label.</summary>
    [RelayCommand]
    private void ApplyPersonalityType()
    {
        string name = SelectedPersonalityType.Replace(NewgenSuffix, "");
        if (PersonalityTypes.Find(name) is not { } type) return;
        if (PersonalityDesigner.Design(type) is not { } design)
        {
            _status($"No values found for \"{type.Name}\".");
            return;
        }

        string note = design.Exact ? "" : " The published rules also fit another label first, so check the result in FM.";
        Try(() =>
        {
            foreach (var (trait, value) in design.Traits) _player.Personality.Set(trait, value);
            _player.Attributes.Set("Determination", design.Determination);
            _player.Attributes.Set("Leadership", design.Leadership);
        }, $"{FullName}: set up for \"{type.Name}\" (Determination {design.Determination}, Leadership {design.Leadership}). Reopen the page in FM to see the label.{note}");
    }

    // ---- Freezing ------------------------------------------------------------------------------

    public bool CanFreeze => _freeze is not null;

    /// <summary>Puts a remembered lock back on the field it names; false when this person has no such field.</summary>
    public bool RestoreFreeze(string key, byte[] value) => FreezeKeys.Restore(Categories, Numbers, key, value);

    /// <summary>Locks every attribute on the Technical, Mental, Physical, Goalkeeping and hidden tabs at its current value.</summary>
    [RelayCommand]
    private void FreezeAll()
    {
        var fields = Categories.Where(c => AttributeTabs.Any(t => t.Title == c.Title)).SelectMany(c => c.Fields).ToList();
        foreach (var f in fields) f.Frozen = true;
        _status($"{FullName}: {fields.Count} attributes frozen. FM can no longer change them while the editor is attached.");
    }

    [RelayCommand]
    private void UnfreezeAll()
    {
        foreach (var f in Categories.SelectMany(c => c.Fields)) f.Frozen = false;
        foreach (var n in Numbers) n.Frozen = false;
        _status($"{FullName}: everything unfrozen.");
    }

    // ---- Quick actions -------------------------------------------------------------------------

    [RelayCommand]
    private void AttributesUp() => Try(() => AdjustVisible(+1), $"{FullName}: all technical, mental and physical attributes +1.");

    [RelayCommand]
    private void AttributesDown() => Try(() => AdjustVisible(-1), $"{FullName}: all technical, mental and physical attributes −1.");

    [RelayCommand]
    private void MaxPotential() => Try(() => _player.PotentialAbility.Set(200), $"{FullName}: potential ability set to 200.");

    [RelayCommand]
    private void MatchCaToPa() => Try(() => _player.CurrentAbility.Set(_player.PotentialAbility.Get()),
        $"{FullName}: current ability raised to match potential.");

    [RelayCommand]
    private void PerfectHidden() => Try(() =>
    {
        _player.Attributes.Set("Consistency", 20);
        _player.Attributes.Set("ImportantMatches", 20);
        _player.Attributes.Set("Versatility", 20);
        _player.Attributes.Set("InjuryProneness", 1);
        _player.Attributes.Set("Dirtiness", 1);
    }, $"{FullName}: hidden attributes set to ideal (Consistency/Important Matches/Versatility 20, Injury Proneness/Dirtiness 1).");

    private void AdjustVisible(int delta)
    {
        foreach (var field in VisibleAttributeTabs.SelectMany(Tab).Where(f => f.Name is not ("LeftFoot" or "RightFoot")))
            _player.Attributes.Set(field.Name, field.Value + delta);
    }

    private void Try(Action action, string done)
    {
        try
        {
            action();
            Refresh();
            _status(done);
        }
        catch (Exception ex)
        {
            _status($"Failed: {ex.Message}");
        }
    }
}
