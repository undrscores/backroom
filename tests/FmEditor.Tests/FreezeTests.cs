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

    [Fact]
    public void Locks_with_an_owner_can_be_saved_and_put_back_by_name()
    {
        var (mem, bytes, freezes, _, _) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Mental/Determination", () => true, "S:7|Izabela");
        freezes.Freeze(mem, (nint)At + 1, 1, "Mental/Anticipation", () => true);   // no owner: not saved

        var saved = Assert.Single(freezes.Saved());
        Assert.Equal(("S:7|Izabela", "Mental/Determination"), (saved.Owner, saved.Key));
        Assert.Equal([12], saved.Value);

        // A new session: the game holds something else, the remembered value wins.
        var later = new FreezeList();
        bytes[0] = 3;
        later.Restore(mem, (nint)At, saved.Value, saved.Key, () => true, saved.Owner);
        Assert.Equal(1, later.Enforce(mem));
        Assert.Equal(12, bytes[0]);
    }

    [Fact]
    public void Version_changes_only_when_a_lock_really_changes()
    {
        var (mem, _, freezes, journal, guard) = Build();
        int v0 = freezes.Version;
        freezes.Freeze(mem, (nint)At, 1, "x", () => true, "P:1|A");
        int v1 = freezes.Version;
        Assert.NotEqual(v0, v1);

        guard.Write((nint)At, (byte)12);                 // same value: nothing to save
        Assert.Equal(v1, freezes.Version);
        guard.Write((nint)At, (byte)15);                 // a real edit changes the kept value
        Assert.NotEqual(v1, freezes.Version);
    }

    [Fact]
    public void A_lock_dropped_because_its_object_is_gone_is_handed_over_once()
    {
        var (mem, _, freezes, _, _) = Build();
        bool alive = true;
        freezes.Freeze(mem, (nint)At, 1, "Mental/Determination", () => alive, "S:7|Izabela");

        alive = false;
        freezes.Enforce(mem);

        Assert.Equal(0, freezes.Count);
        var lost = Assert.Single(freezes.TakeLost());
        Assert.Equal("S:7|Izabela", lost.Owner);
        Assert.Empty(freezes.TakeLost());
    }

    [Fact]
    public void Saved_locks_survive_a_settings_round_trip_and_junk_is_dropped()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-freeze-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new UserSettings { Freezes = [new SavedFreeze("P:1|A", "Mental/Pace", [14]), new SavedFreeze("", "x", [1])] };
            settings.Save(folder);
            var loaded = UserSettings.Load(folder);
            var only = Assert.Single(loaded.Freezes);
            Assert.Equal([14], only.Value);

            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"Freezes":[null,{"Owner":"P:1|A","Key":"k","Value":null}]}""");
            Assert.Empty(UserSettings.Load(folder).Freezes);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void One_lock_can_be_released_by_person_and_field_name()
    {
        var (mem, _, freezes, _, _) = Build();
        freezes.Freeze(mem, (nint)At, 1, "Mental/Determination", () => true, "S:7|Izabela");
        freezes.Freeze(mem, (nint)At + 1, 1, "Mental/Anticipation", () => true, "S:7|Izabela");

        Assert.False(freezes.Unfreeze("S:8|Other", "Mental/Determination"));
        Assert.True(freezes.Unfreeze("S:7|Izabela", "Mental/Determination"));
        Assert.False(freezes.IsFrozen((nint)At));
        Assert.True(freezes.IsFrozen((nint)At + 1));
    }
}
