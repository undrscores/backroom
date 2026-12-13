using FmEditor.Game;
using FmEditor.Memory;
using Xunit;

namespace FmEditor.Tests;

public class FreezeTests
{
    private const long At = 0x1000;

    private static (FakeMemory Mem, byte[] Bytes, FreezeList Freezes, WriteJournal Journal, ObjectGuard Guard) Build(bool current = true)
    {
        var mem = new FakeMemory();
        var bytes = mem.Map((nint)At, 0x40);
        bytes[0] = 12; bytes[1] = 13; bytes[2] = 14; bytes[3] = 15;
        var journal = new WriteJournal(mem);
        var freezes = new FreezeList();
        journal.Written += freezes.NoteWrite;
        var guard = new ObjectGuard(journal, () => current);
        return (mem, bytes, freezes, journal, guard);
    }

    [Fact]
    public void A_value_the_game_changes_is_put_back()
    {
        var (mem, bytes, freezes, _, _) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Pace", () => true);

        bytes[0] = 9;                                   // the game changes it
        Assert.Equal(1, freezes.Enforce(mem));
        Assert.Equal(12, bytes[0]);

        Assert.Equal(0, freezes.Enforce(mem));          // nothing to repair the second time
    }

    [Fact]
    public void An_edit_through_the_editor_becomes_the_new_frozen_value()
    {
        var (mem, bytes, freezes, _, guard) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Pace", () => true);

        guard.Write((nint)At, (byte)20);                // the user moves the slider
        freezes.Enforce(mem);
        Assert.Equal(20, bytes[0]);
    }

    [Fact]
    public void An_edit_that_matches_what_the_game_just_wrote_still_counts()
    {
        // The game changed the value to 9 and the user then typed 9: the journal skips an unchanged write,
        // but the lock must still follow the user, not snap back to 12.
        var (mem, bytes, freezes, _, guard) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Pace", () => true);
        bytes[0] = 9;

        guard.Write((nint)At, (byte)9);
        freezes.Enforce(mem);
        Assert.Equal(9, bytes[0]);
    }

    [Fact]
    public void Undo_moves_the_frozen_value_back_too()
    {
        var (mem, bytes, freezes, journal, guard) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Pace", () => true);
        guard.Write((nint)At, (byte)20);

        journal.Undo();
        freezes.Enforce(mem);
        Assert.Equal(12, bytes[0]);
    }

    [Fact]
    public void A_block_write_updates_every_frozen_value_it_covers()
    {
        var (mem, bytes, freezes, _, guard) = Build();
        freezes.Freeze(mem, (nint)At, 1, "A", () => true);
        freezes.Freeze(mem, (nint)At + 2, 1, "C", () => true);

        guard.TryWriteBytes((nint)At, [1, 2, 3, 4]);
        bytes[0] = 99; bytes[2] = 99;
        freezes.Enforce(mem);
        Assert.Equal([1, 2, 3, 4], bytes[..4]);
    }

    [Fact]
    public void Two_byte_values_are_kept_whole()
    {
        var (mem, bytes, freezes, _, _) = Build();
        bytes[4] = 0x10; bytes[5] = 0x27;               // 10000
        freezes.Freeze(mem, (nint)At + 4, 2, "Condition", () => true);

        bytes[4] = 0; bytes[5] = 0;
        freezes.Enforce(mem);
        Assert.Equal([0x10, 0x27], bytes[4..6]);
    }

    [Fact]
    public void A_lock_on_a_replaced_object_is_dropped_without_writing()
    {
        var (mem, bytes, freezes, _, _) = Build();
        bool current = true;
        freezes.Freeze(mem, (nint)At, 1, "Pace", () => current);
        current = false;                                 // another save was loaded

        bytes[0] = 9;
        Assert.Equal(0, freezes.Enforce(mem));
        Assert.Equal(9, bytes[0]);
        Assert.Equal(0, freezes.Count);
    }

    [Fact]
    public void Unfreeze_and_clear_release_the_locks()
    {
        var (mem, bytes, freezes, _, _) = Build();
        freezes.Freeze(mem, (nint)At, 1, "A", () => true);
        freezes.Freeze(mem, (nint)At + 1, 1, "B", () => true);
        Assert.True(freezes.IsFrozen((nint)At));

        Assert.True(freezes.Unfreeze((nint)At));
        Assert.False(freezes.IsFrozen((nint)At));
        freezes.Clear();
        Assert.Equal(0, freezes.Count);

        bytes[0] = 1; bytes[1] = 1;
        Assert.Equal(0, freezes.Enforce(mem));
    }
}
