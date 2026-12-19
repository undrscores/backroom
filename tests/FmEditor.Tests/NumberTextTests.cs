using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class NumberTextTests
{
    [Theory]
    [InlineData("5000000", 5_000_000)]
    [InlineData("5,000,000", 5_000_000)]
    [InlineData("5.000.000", 5_000_000)]
    [InlineData("5 000 000 kr", 5_000_000)]
    [InlineData("€5M", 5_000_000)]
    [InlineData("1.5m", 1_500_000)]
    [InlineData("1,5m", 1_500_000)]
    [InlineData("£250k", 250_000)]
    [InlineData("-951", -951)]
    [InlineData("15", 15)]
    [InlineData("30%", 30)]
    public void Reads_numbers_the_way_people_type_them(string text, long expected)
    {
        Assert.True(NumberText.TryParse(text, out long value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("lots")]
    [InlineData("12.5")]        // not thousands, and no scale: too unclear to guess
    [InlineData("1,00")]
    [InlineData("99999999999999999999b")]
    public void Refuses_what_it_cannot_read(string? text) => Assert.False(NumberText.TryParse(text, out _));
}
