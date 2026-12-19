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
    AppearanceFee = 0x20,
    GoalBonus = 0x21,
    CleanSheetBonus = 0x22,
    UnusedSubstituteFee = 0x26,
}

/// <summary>What an addon's value is; Unknown for kinds the editor cannot name.</summary>
public enum AddonUnit { Money, Percent, Unknown }

/// <summary>
/// One entry of a contract's addon list: <see cref="Amount"/> is money in the base currency (GBP) and
/// <see cref="Param"/> is a percentage or a game/goal count, depending on the type.
/// </summary>
public sealed record ContractAddon(int Index, AddonType Type, int Amount, int Param)
{
    public AddonUnit Unit => !IsKnown((ushort)Type) ? AddonUnit.Unknown
        : Type is AddonType.YearlyWageRise or AddonType.RelegationWageDrop ? AddonUnit.Percent : AddonUnit.Money;

    public bool IsReleaseClause => Type is AddonType.MinimumFeeReleaseClause or AddonType.RelegationReleaseClause;

    /// <summary>Kinds that need only one value, so the editor can create them. The others also need a number of games or goals.</summary>
    public static IReadOnlyList<AddonType> Addable { get; } =
    [
        AddonType.MinimumFeeReleaseClause, AddonType.RelegationReleaseClause, AddonType.YearlyWageRise, AddonType.RelegationWageDrop,
        AddonType.AppearanceFee, AddonType.GoalBonus, AddonType.CleanSheetBonus, AddonType.UnusedSubstituteFee,
    ];

    public string Label => Type switch
    {
        AddonType.YearlyWageRise => "Yearly wage rise (%)",
        AddonType.RelegationWageDrop => "Top division relegation wage drop (%)",
        AddonType.MinimumFeeReleaseClause => "Minimum fee release clause",
        AddonType.RelegationReleaseClause => "Relegation release clause",
        AddonType.AppearanceFee => "Appearance fee",
        AddonType.GoalBonus => "Goal bonus",
        AddonType.CleanSheetBonus => "Clean sheet bonus",
        AddonType.UnusedSubstituteFee => "Unused substitute fee",
        AddonType.SeasonalLandmarkGoalBonus => $"Landmark goal bonus (after {Param} league goals)",
        AddonType.WageAfterLeagueGames => $"Wage after {Param} league games (per week)",
        _ => $"Other clause (type 0x{(ushort)Type:X2})",
    };

    /// <summary>The most the stored (base currency) amount may be set to: release clauses run to many millions.</summary>
    public int MaxBase => IsReleaseClause ? 1_000_000_000 : 1_000_000;

    public static bool IsKnown(ushort type) => Enum.IsDefined(typeof(AddonType), type);
}
