namespace FmEditor.Game;

public enum SquadAction
{
    HealInjuries,
    FullFitness,
    FullMatchSharpness,
    MaxHappiness,
    AttributesUp,
    AttributesDown,
    MaxPotential,
    MatchCaToPa,
    PerfectHidden,
}

public sealed record SquadActionOption(SquadAction Action, string Name, string Description);

public readonly record struct SquadActionResult(int Targets, int Applied, int Failed, string? FirstError);

/// <summary>Confirmed quick actions applied to the players currently in the list.</summary>
public static class SquadActions
{
    public static IReadOnlyList<SquadActionOption> Options { get; } =
    [
        new(SquadAction.HealInjuries, "Heal injuries", "Cut each current injury to a few days; press Continue in FM to clear it."),
        new(SquadAction.FullFitness, "Fitness 10000", "Set fitness to 10000."),
        new(SquadAction.FullMatchSharpness, "Match sharpness 10000", "Set match sharpness to 10000."),
        new(SquadAction.MaxHappiness, "Happiness 20", "Set happiness to 20."),
        new(SquadAction.AttributesUp, "Attributes +1", "Raise technical, mental and physical attributes by 1."),
        new(SquadAction.AttributesDown, "Attributes -1", "Lower technical, mental and physical attributes by 1."),
        new(SquadAction.MaxPotential, "PA 200", "Set potential ability to 200."),
        new(SquadAction.MatchCaToPa, "CA = PA", "Set current ability to potential ability."),
        new(SquadAction.PerfectHidden, "Ideal hidden attributes", "Set consistency, important matches and versatility to 20; injury proneness and dirtiness to 1."),
    ];

    private static readonly string[] VisibleAttributes = PlayerFieldGroups.AttributeTabs
        .Where(tab => tab.Title is "Technical" or "Mental" or "Physical")
        .SelectMany(tab => tab.Names)
        .Where(name => name is not ("LeftFoot" or "RightFoot"))
        .ToArray();

    public static SquadActionResult Apply(IReadOnlyList<Player> players, SquadAction action)
    {
        int applied = 0, failed = 0;
        string? firstError = null;
        foreach (var player in players)
        {
            try
            {
                if (Apply(player, action)) applied++;
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= ex.Message;
            }
        }

        return new SquadActionResult(players.Count, applied, failed, firstError);
    }

    private static bool Apply(Player player, SquadAction action)
    {
        switch (action)
        {
            case SquadAction.HealInjuries:
                var injuries = player.Injuries;
                foreach (var injury in injuries) injury.Heal();
                return injuries.Count > 0;
            case SquadAction.FullFitness:
                player.Condition.Set(player.Condition.Max);
                return true;
            case SquadAction.FullMatchSharpness:
                player.MatchSharpness.Set(player.MatchSharpness.Max);
                return true;
            case SquadAction.MaxHappiness:
                player.Happiness.Set(player.Happiness.Max);
                return true;
            case SquadAction.AttributesUp:
                AdjustVisible(player, 1);
                return true;
            case SquadAction.AttributesDown:
                AdjustVisible(player, -1);
                return true;
            case SquadAction.MaxPotential:
                player.PotentialAbility.Set(player.PotentialAbility.Max);
                return true;
            case SquadAction.MatchCaToPa:
                player.CurrentAbility.Set(player.PotentialAbility.Get());
                return true;
            case SquadAction.PerfectHidden:
                player.Attributes.Set("Consistency", 20);
                player.Attributes.Set("ImportantMatches", 20);
                player.Attributes.Set("Versatility", 20);
                player.Attributes.Set("InjuryProneness", 1);
                player.Attributes.Set("Dirtiness", 1);
                return true;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown squad action.");
        }
    }

    private static void AdjustVisible(Player player, int delta)
    {
        foreach (var name in VisibleAttributes)
            player.Attributes.Set(name, player.Attributes.Get(name) + delta);
    }
}
