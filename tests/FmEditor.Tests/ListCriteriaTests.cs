using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class ListCriteriaTests
{
    private static PlayerSummary Player(string club = "Hammarby", bool female = false, int ca = 100, int pa = 150,
        DateOnly? expiry = null, byte[]? positions = null) =>
        new(null!, 1, "Test", club, "Sweden", null, ca, pa, positions ?? new byte[15], new byte[10])
        { IsFemale = female, ContractExpiry = expiry };

    private static readonly PersonCriteria Anyone = new();

    [Fact]
    public void Empty_criteria_match_everyone() =>
        Assert.True(new PlayerCriteria(Anyone).Matches(Player(), 25, "test\nhammarby\nsweden"));

    [Theory]
    [InlineData(GenderFilter.Women, true, true)]
    [InlineData(GenderFilter.Women, false, false)]
    [InlineData(GenderFilter.Men, true, false)]
    [InlineData(GenderFilter.Men, false, true)]
    [InlineData(GenderFilter.Any, true, true)]
    public void Gender_filter(GenderFilter filter, bool female, bool expected) =>
        Assert.Equal(expected, new PersonCriteria(Gender: filter).GenderFits(female));

    [Theory]
    [InlineData(18, 20, 18, true)]
    [InlineData(18, 20, 20, true)]
    [InlineData(18, 20, 17, false)]
    [InlineData(18, 20, 21, false)]
    public void Age_range_is_inclusive(int min, int max, int age, bool expected) =>
        Assert.Equal(expected, new PersonCriteria(MinAge: min, MaxAge: max).AgeFits(age));

    [Fact]
    public void Unknown_age_fails_any_age_limit_but_passes_without_one()
    {
        Assert.False(new PersonCriteria(MaxAge: 30).AgeFits(null));
        Assert.False(new PersonCriteria(MinAge: 16).AgeFits(null));
        Assert.True(Anyone.AgeFits(null));
    }

    [Fact]
    public void Search_text_and_my_club()
    {
        var criteria = new PersonCriteria(TextSearch.Fold("bonmati"), MyClub: "Barcelona");
        Assert.True(criteria.Matches(TextSearch.Fold("Aitana Bonmatí\nBarcelona\nSpain"), "Barcelona", true, 27));
        Assert.False(criteria.Matches(TextSearch.Fold("Aitana Bonmatí\nBarcelona\nSpain"), "Elsewhere", true, 27));
        Assert.False(criteria.Matches(TextSearch.Fold("Someone Else\nBarcelona\nSpain"), "Barcelona", true, 27));
    }

    [Fact]
    public void Search_terms_can_match_across_name_club_and_nation()
    {
        var criteria = new PersonCriteria(TextSearch.Fold("Spain Aitana"));

        Assert.True(criteria.Matches(TextSearch.Fold("Aitana Bonmatí\nBarcelona\nSpain"), "Barcelona", true, 27));
        Assert.False(criteria.Matches(TextSearch.Fold("Aitana Bonmatí\nBarcelona\nFrance"), "Barcelona", true, 27));
    }

    [Fact]
    public void Ability_and_expiry_limits()
    {
        var p = Player(ca: 120, pa: 160, expiry: new DateOnly(2028, 6, 30));
        Assert.True(new PlayerCriteria(Anyone, MinCa: 120, MinPa: 160, ExpiresByYear: 2028).Matches(p, 20, ""));
        Assert.False(new PlayerCriteria(Anyone, MinCa: 121).Matches(p, 20, ""));
        Assert.False(new PlayerCriteria(Anyone, MinPa: 161).Matches(p, 20, ""));
        Assert.False(new PlayerCriteria(Anyone, ExpiresByYear: 2027).Matches(p, 20, ""));
    }

    [Fact]
    public void A_player_with_no_contract_fails_an_expiry_limit() =>
        Assert.False(new PlayerCriteria(Anyone, ExpiresByYear: 2030).Matches(Player(expiry: null), 20, ""));

    [Fact]
    public void Position_needs_a_rating_of_fifteen()
    {
        var positions = new byte[15];
        positions[3] = 15;
        positions[4] = 14;
        var p = Player(positions: positions);
        Assert.True(new PlayerCriteria(Anyone, PositionIndex: 3).Matches(p, 20, ""));
        Assert.False(new PlayerCriteria(Anyone, PositionIndex: 4).Matches(p, 20, ""));
        Assert.True(new PlayerCriteria(Anyone, PositionIndex: -1).Matches(p, 20, ""));
    }
}
