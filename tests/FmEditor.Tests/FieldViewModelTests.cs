using FmEditor.App.ViewModels;
using Xunit;

namespace FmEditor.Tests;

public class FieldViewModelTests
{
    [Theory]
    [InlineData(-5, 1, 5)]
    [InlineData(18, 18, 90)]
    [InlineData(99, 20, 100)]
    public void Text_entry_shows_the_value_stored_after_clamping(int entered, int expected, byte expectedRaw)
    {
        var (_, player) = PlayerTests.Build();
        var field = new FieldViewModel(player.Attributes, "Finishing", _ => { });

        field.Value = entered;

        Assert.Equal(expected, field.Value);
        Assert.Equal(expectedRaw, player.Attributes.GetRaw("Finishing"));
    }
}
