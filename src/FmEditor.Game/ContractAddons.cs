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

public enum AddonUnit { Money, Percent }

/// <summary>
/// One entry of a contract's addon list: <see cref="Amount"/> is money in the base currency (GBP) and
/// <see cref="Param"/> is a percentage or a game/goal count, depending on the type.
/// </summary>
public sealed record ContractAddon(int Index, AddonType Type, int Amount, int Param)
{
    public AddonUnit Unit => Type is AddonType.YearlyWageRise or AddonType.RelegationWageDrop ? AddonUnit.Percent : AddonUnit.Money;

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
        _ => Type.ToString(),
    };

    /// <summary>The most the stored (base currency) amount may be set to: release clauses run to many millions.</summary>
    public int MaxBase => Type is AddonType.MinimumFeeReleaseClause or AddonType.RelegationReleaseClause ? 1_000_000_000 : 1_000_000;

    public static bool IsKnown(ushort type) => Enum.IsDefined(typeof(AddonType), type);
}
