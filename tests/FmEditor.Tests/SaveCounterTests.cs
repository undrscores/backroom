using FmEditor.Game;
using FmEditor.Memory;
using Xunit;

namespace FmEditor.Tests;

/// <summary>
/// The session tells the journal whether the game still has the save it read (FM's count of saves loaded). After a
/// reload the same player can sit at the same address with the same ID, so the per-object checks alone would let a
/// write through; the count does not.
/// </summary>
public class SaveCounterTests
{
    private static (FakeMemory Memory, WriteJournal Journal, Player Player, Func<bool> SetLoaded) Build()
    {
        var (memory, plain) = PlayerTests.Build();
        var journal = new WriteJournal(memory);
        bool loaded = false;
        journal.SameSave = () => !loaded;
        var player = new Player(journal, GameLayout.Load(GameLayout.FindLayoutFile("0.9.2562.0")!), plain.Address);
        return (memory, journal, player, () => loaded = true);
    }

    [Fact]
    public void Nothing_is_written_once_the_game_has_loaded_a_save_even_with_the_same_player_at_the_same_address()
    {
        var (_, _, player, loadSave) = Build();
        int finishing = player.Attributes.Get("Finishing");
        Assert.True(player.IsCurrent);

        loadSave();

        Assert.False(player.IsCurrent);
        var refused = Assert.Throws<StaleObjectException>(() => player.Attributes.Set("Finishing", 20));
        Assert.Contains("loaded a save", refused.Message);
        Assert.Throws<StaleObjectException>(() => player.PotentialAbility.Set(200));
        Assert.Equal(finishing, player.Attributes.Get("Finishing"));
    }

    [Fact]
    public void A_refused_write_leaves_nothing_to_undo()
    {
        var (_, journal, player, loadSave) = Build();
        loadSave();
        Assert.Throws<StaleObjectException>(() => player.Attributes.Set("Finishing", 20));
        Assert.Equal((0, 0), journal.Undo());
    }

    [Fact]
    public void A_frozen_value_is_let_go_after_a_load_rather_than_written_into_the_new_save()
    {
        var (memory, journal, player, loadSave) = Build();
        var freezes = new FreezeList();
        nint address = player.Attributes.AddressOf("Finishing");
        freezes.Freeze(memory, address, 1, "Finishing", () => player.IsCurrent, owner: "P:1");

        loadSave();
        memory.Write(address, (byte)1);   // the new save's value

        Assert.Equal(0, freezes.Enforce(journal));
        Assert.Equal(1, memory.Read<byte>(address));
        Assert.Single(freezes.TakeLost());
    }

    [Fact]
    public void Writes_straight_through_the_journal_are_refused_too()
    {
        var (_, journal, player, loadSave) = Build();
        loadSave();
        Assert.Throws<StaleObjectException>(() => journal.TryWriteBytes(player.Address, [1]));
    }

    [Fact]
    public void A_counter_that_cannot_be_read_counts_as_a_change()
    {
        var (_, journal, _, _) = Build();
        journal.SameSave = () => throw new InvalidOperationException("unreadable");
        Assert.False(journal.IsSameSave);
    }
}
