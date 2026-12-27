namespace FmEditor.Game;

/// <summary>What a contract addon (bonus or clause) is. Values are the game's own type codes.</summary>
public enum AddonType : ushort
{
    MinimumFeeReleaseClause = 0x00,
    RelegationReleaseClause = 0x01,
    YearlyWageRise = 0x03,
    SeasonalLandmarkGoalBonus = 0x0A,
    WageAfterLeagueGames = 0x0D,
    RelegationWageDrop = 0x0F,
    ForeignReleaseClause = 0x10,
    AppearanceFee = 0x20,
    GoalBonus = 0x21,
    CleanSheetBonus = 0x22,
    UnusedSubstituteFee = 0x26,
    AssistBonus = 0x27,
}

/// <summary>What an addon's value is; Unknown for kinds the editor cannot name.</summary>
public enum AddonUnit { Money, Percent, Unknown }

/// <summary>
/// One entry of a contract's addon list: <see cref="Amount"/> is money in the base currency (GBP) and
/// <see cref="Param"/> is a percentage or a game/goal count, depending on the type.
/// </summary>
public sealed record ContractAddon(int Index, AddonType Type, int Amount, int Param)
{
    /// <summary>
    /// Added after signing, mostly in a contract's last year: the person means to leave (or look around) when it ends.
    /// Not in <see cref="AddonType"/> because it is a state rather than something to agree or edit.
    /// </summary>
    public const ushort LeavingMarker = 0x36;

    /// <summary>Kinds holding one large fee that have not been matched to a name on screen.</summary>
    private static readonly ushort[] UnnamedFees = [0x02, 0x11, 0x12, 0x1B, 0x1F, 0x37];

    /// <summary>A release clause or another clause that is a single fee.</summary>
    public bool IsFeeClause => IsReleaseClause || (UnnamedFees.Contains((ushort)Type) && Unit == AddonUnit.Money);

    // Kinds without a name still hold money when the amount is set; -1 means the entry has none.
    public AddonUnit Unit => !IsKnown((ushort)Type) ? (Amount >= 0 ? AddonUnit.Money : AddonUnit.Unknown)
        : Type is AddonType.YearlyWageRise or AddonType.RelegationWageDrop ? AddonUnit.Percent : AddonUnit.Money;

    public bool IsReleaseClause => Type is AddonType.MinimumFeeReleaseClause or AddonType.RelegationReleaseClause or AddonType.ForeignReleaseClause;

    /// <summary>Kinds that need only one value, so the editor can create them. The others also need a number of games or goals.</summary>
    public static IReadOnlyList<AddonType> Addable { get; } =
    [
        AddonType.MinimumFeeReleaseClause, AddonType.ForeignReleaseClause, AddonType.RelegationReleaseClause, AddonType.YearlyWageRise, AddonType.RelegationWageDrop,
        AddonType.AppearanceFee, AddonType.GoalBonus, AddonType.AssistBonus, AddonType.CleanSheetBonus, AddonType.UnusedSubstituteFee,
    ];

    public string Label => Type switch
    {
        AddonType.YearlyWageRise => "Yearly wage rise (%)",
        AddonType.RelegationWageDrop => "Top division relegation wage drop (%)",
        AddonType.MinimumFeeReleaseClause => "Minimum fee release clause",
        AddonType.ForeignReleaseClause => "Minimum fee release clause (foreign clubs)",
        AddonType.RelegationReleaseClause => "Relegation release clause",
        AddonType.AppearanceFee => "Appearance fee",
        AddonType.GoalBonus => "Goal bonus",
        AddonType.AssistBonus => "Assist bonus",
        AddonType.CleanSheetBonus => "Clean sheet bonus",
        AddonType.UnusedSubstituteFee => "Unused substitute fee",
        AddonType.SeasonalLandmarkGoalBonus => $"Landmark goal bonus (after {Param} league goals)",
        AddonType.WageAfterLeagueGames => $"Wage after {Param} league games (per week)",
        (AddonType)LeavingMarker => "Leaving / exploring options at end of contract",
        _ => $"Unidentified clause (0x{(ushort)Type:X2})",
    };

    /// <summary>The most the stored (base currency) amount may be set to: release clauses run to many millions.</summary>
    public int MaxBase => IsFeeClause ? 1_000_000_000 : 1_000_000;

    public static bool IsKnown(ushort type) => Enum.IsDefined(typeof(AddonType), type);
}
