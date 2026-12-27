using System.Globalization;
using FmEditor.App;
using Xunit;

namespace FmEditor.Tests;

public class NumberBoxTests
{
    private static readonly NumberTextConverter Box = new();

    [Theory]
    [InlineData(15, "15")]
    [InlineData(10000, "10,000")]
    [InlineData(-250000, "-250,000")]
    [InlineData(582050562, "582,050,562")]
    public void What_a_box_shows_reads_back_as_the_same_number(int number, string shown)
    {
        Assert.Equal(shown, Box.Convert(number, typeof(string), null, CultureInfo.CurrentCulture));
        Assert.Equal(number, Box.ConvertBack(shown, typeof(int), null, CultureInfo.CurrentCulture));
        Assert.Equal(shown, Box.Convert((long)number, typeof(string), null, CultureInfo.CurrentCulture));
        Assert.Equal((long)number, Box.ConvertBack(shown, typeof(long), null, CultureInfo.CurrentCulture));
    }

    [Theory]
    [InlineData(0, "0 items")]
    [InlineData(1, "1 item")]
    [InlineData(1200, "1,200 items")]
    public void Counts_read_naturally(int count, string text)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { Assert.Equal(text, Plural.Of(count, "item")); }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
