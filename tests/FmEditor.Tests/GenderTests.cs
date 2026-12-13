using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class GenderTests
{
    // Flag bytes seen in the game: 0x10, 0x12, 0x50, 0x52 for women; 0x00, 0x02, 0x40, 0x42 for men.
    [Theory]
    [InlineData(0x10, true)]
    [InlineData(0x12, true)]
    [InlineData(0x50, true)]
    [InlineData(0x52, true)]
    [InlineData(0x00, false)]
    [InlineData(0x02, false)]
    [InlineData(0x40, false)]
    [InlineData(0x42, false)]
    public void The_flag_bit_tells_women_from_men(byte flags, bool woman)
    {
        Assert.Equal(woman, Gender.IsFemale(flags));
        Assert.Equal(woman ? "F" : "M", Gender.Label(Gender.IsFemale(flags)));
    }

    [Fact]
    public void Player_and_staff_use_the_same_person_offset()
    {
        var layout = GameLayout.Load(GameLayout.FindLayoutFile("0.9.2562.0")!);
        Assert.Equal(layout.Player["genderFlags"] - layout.Player["personId"], layout.Staff["genderFlags"] - layout.Staff["personId"]);
    }
}
