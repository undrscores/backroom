namespace FmEditor.Game;

public enum GenderFilter { Any, Women, Men }

/// <summary>The filter rules players and staff share: search text, my club, gender and age range.</summary>
public sealed record PersonCriteria(
    string FoldedText = "",
    string MyClub = "",
    GenderFilter Gender = GenderFilter.Any,
    int? MinAge = null,
    int? MaxAge = null)
{
    private readonly string[] _foldedTerms = TextSearch.SplitTerms(FoldedText);

    /// <param name="searchKey">Name, club and nation folded with <see cref="TextSearch.Fold"/>.</param>
    public bool Matches(string searchKey, string club, bool isFemale, int? age) =>
        TextSearch.ContainsAllTerms(searchKey, _foldedTerms)
        && (MyClub.Length == 0 || club == MyClub)
        && GenderFits(isFemale)
        && AgeFits(age);

    public bool GenderFits(bool isFemale) => Gender switch
    {
        GenderFilter.Women => isFemale,
        GenderFilter.Men => !isFemale,
        _ => true,
    };

    /// <summary>A person with no known birth date never passes an age limit.</summary>
    public bool AgeFits(int? age) => (MinAge is null || age >= MinAge) && (MaxAge is null || age <= MaxAge);
}

/// <summary>The player-only rules on top of <see cref="PersonCriteria"/>. Shortlist, role and attribute filters stay with the list.</summary>
public sealed record PlayerCriteria(
    PersonCriteria Person,
    int? MinCa = null,
    int? MinPa = null,
    int? ExpiresByYear = null,
    int PositionIndex = -1)
{
    /// <summary>A position counts as playable at "accomplished" (15) or better.</summary>
    public const int PlayableRating = 15;

    public bool Matches(PlayerSummary p, int? age, string searchKey) =>
        Person.Matches(searchKey, p.Club, p.IsFemale, age)
        && (MinCa is null || p.CurrentAbility >= MinCa)
        && (MinPa is null || p.PotentialAbility >= MinPa)
        && (ExpiresByYear is null || (p.ContractExpiry is { } expiry && expiry.Year <= ExpiresByYear))
        && (PositionIndex < 0 || p.Positions[PositionIndex] >= PlayableRating);
}
