using FmEditor.Game;
using FmEditor.Memory;
using Xunit;

namespace FmEditor.Tests;

/// <summary>
/// Player-coaches and the human manager keep extra data in front of their person block, so their IDs, names,
/// personality, birth date and contract sit further along (0xF8 and 0x340 bytes). Reading or writing them at the plain
/// offsets would hit the wrong bytes.
/// </summary>
public class PersonBlockTests
{
    private const long ObjectAt = 0x1000_0000;
    private static GameLayout Layout => GameLayout.Load(GameLayout.FindLayoutFile("0.9.2562.0")!);

    /// <summary>Lays out an ID, a first and last name and a birth date for a person block pushed along by <paramref name="shift"/>.</summary>
    private static void WritePerson(FakeMemory mem, ObjectLayout layout, int shift, int id, string first, string last, long textsAt)
    {
        mem.Write((nint)(ObjectAt + layout.At("personId", shift)), id);
        mem.Write((nint)(ObjectAt + layout.At("dateOfBirth", shift)), 0x07DA014E);   // 30/11/2010
        WriteName(mem, (nint)(ObjectAt + layout.At("firstName", shift)), first, textsAt);
        WriteName(mem, (nint)(ObjectAt + layout.At("lastName", shift)), last, textsAt + 0x100);
    }

    private static void WriteName(FakeMemory mem, nint field, string name, long at)
    {
        mem.Map((nint)at, 8);
        mem.WritePointer(field, (nint)at);
        mem.WritePointer((nint)at, (nint)(at + 0x10));
        mem.WriteLengthPrefixed((nint)(at + 0x10), name);
    }

    [Fact]
    public void Fields_from_the_person_block_on_move_and_the_ones_before_it_stay_put()
    {
        var p = Layout.Player;
        Assert.Equal(0x288, p.PersonBlock);
        Assert.Equal([0, 0xF8], p.PersonBlockShifts);
        Assert.Equal(p["firstName"] + 0xF8, p.At("firstName", 0xF8));
        Assert.Equal(p["contract"] + 0xF8, p.At("contract", 0xF8));
        Assert.Equal(p["genderFlags"] + 0xF8, p.At("genderFlags", 0xF8));
        Assert.Equal(p["currentAbility"], p.At("currentAbility", 0xF8));
        Assert.Equal(p["playingData"], p.At("playingData", 0xF8));
        Assert.Equal(p["happiness"], p.At("happiness", 0xF8));

        var s = Layout.Staff;
        Assert.Equal([0, 0x340], s.PersonBlockShifts);
        Assert.Equal(s["personality"] + 0x340, s.At("personality", 0x340));
        Assert.Equal(s["nonPlayingData"], s.At("nonPlayingData", 0x340));
        Assert.Equal(s["currentReputation"], s.At("currentReputation", 0x340));
    }

    [Fact]
    public void A_plain_player_keeps_the_plain_layout()
    {
        var (_, player) = PlayerTests.Build();
        Assert.Equal(0, player.Shift);
        Assert.Equal(0x3C8, player.Size);
    }

    [Fact]
    public void A_player_coach_is_read_and_written_at_the_shifted_places()
    {
        var layout = Layout;
        var mem = new FakeMemory();
        var obj = mem.Map((nint)ObjectAt, layout.Player.Size + 0xF8);
        WritePerson(mem, layout.Player, 0xF8, 109160, "Paul", "Ifill", 0x3000_0000);
        byte[] personality = [11, 15, 2, 2, 10, 11, 9, 14];
        personality.CopyTo(obj, layout.Player.At("personality", 0xF8));
        obj[layout.Player.At("genderFlags", 0xF8)] = 0x10;

        var player = new Player(mem, layout, (nint)ObjectAt);

        Assert.Equal(0xF8, player.Shift);
        Assert.Equal(109160, player.PersonId);
        Assert.Equal("Paul Ifill", player.FullName);
        Assert.Equal(new DateOnly(2010, 11, 30), player.DateOfBirth);
        Assert.Equal(15, player.Personality.Get("Ambition"));

        // The write lands in the shifted block, not in the bytes a plain player keeps there.
        player.Personality.Set("Ambition", 20);
        Assert.Equal(20, obj[layout.Player.At("personality", 0xF8) + 1]);
        Assert.Equal(0, obj[layout.Player["personality"] + 1]);

        var row = Assert.Single(PlayerIndex.Build(mem, layout, [player]));
        Assert.Equal("Paul Ifill", row.Name);
        Assert.Equal(109160, row.PersonId);
        Assert.Equal(new DateOnly(2010, 11, 30), row.DateOfBirth);
        Assert.True(row.IsFemale);
    }

    [Fact]
    public void Names_that_read_at_both_places_keep_the_smaller_shift()
    {
        var layout = Layout;
        var mem = new FakeMemory();
        mem.Map((nint)ObjectAt, layout.Player.Size + 0xF8);
        WritePerson(mem, layout.Player, 0, 1, "Angelica", "Rosa", 0x3000_0000);
        WritePerson(mem, layout.Player, 0xF8, 2, "Not", "Her", 0x3100_0000);
        Assert.Equal(0, PersonBlock.Detect(mem, layout.Player, (nint)ObjectAt));
    }

    [Fact]
    public void Stray_bytes_do_not_count_as_names()
    {
        Assert.True(PersonBlock.IsNameLike("Zoë"));
        Assert.True(PersonBlock.IsNameLike("O'Neill-Smith"));
        Assert.False(PersonBlock.IsNameLike(""));
        Assert.False(PersonBlock.IsNameLike("\u0001\u0002"));
        Assert.False(PersonBlock.IsNameLike("1234"));
        Assert.False(PersonBlock.IsNameLike(new string('a', 200)));
    }

    [Fact]
    public void The_human_manager_is_read_at_the_shifted_places_and_keeps_his_attributes_where_they_are()
    {
        var layout = Layout;
        var mem = new FakeMemory();
        var obj = mem.Map((nint)ObjectAt, layout.Staff.Size + 0x340);
        WritePerson(mem, layout.Staff, 0x340, 77, "Alex", "Manager", 0x3000_0000);
        byte[] personality = [12, 2, 16, 15, 12, 19, 16, 6];
        personality.CopyTo(obj, layout.Staff.At("personality", 0x340));
        int attributes = layout.Staff["nonPlayingData"] + layout.NonPlayingData["attributes"];
        obj[attributes] = 9;

        var staff = new Staff(mem, layout, (nint)ObjectAt);

        Assert.Equal(0x340, staff.Shift);
        Assert.Equal(77, staff.PersonId);
        Assert.Equal("Alex Manager", staff.FullName);
        Assert.Equal(2, staff.Personality.Get("Ambition"));
        Assert.Equal(9, staff.Tendencies.ReadAll()[0]);

        staff.Personality.Set("Ambition", 5);
        Assert.Equal(5, obj[layout.Staff.At("personality", 0x340) + 1]);
        Assert.Equal(0, obj[layout.Staff["personality"] + 1]);

        var row = Assert.Single(StaffIndex.Build(mem, layout, [staff]));
        Assert.Equal("Alex Manager", row.Name);
        Assert.Equal(77, row.PersonId);
        Assert.Equal(new DateOnly(2010, 11, 30), row.DateOfBirth);
    }
}
