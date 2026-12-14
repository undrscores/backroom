using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>
/// Works out where an object keeps its person block (ID, names, nation, personality, birth date, contract).
/// Most players and staff keep it where the layout says, but player-coaches and the human manager have extra data
/// in front of it (see <see cref="ObjectLayout.PersonBlockShifts"/>). Reading or writing those at the plain offsets
/// would hit the wrong bytes, so each object's shift is found by trying each candidate and keeping the one under which
/// its names read as names.
/// </summary>
public static class PersonBlock
{
    /// <summary>
    /// The shift under which the object at <paramref name="address"/> has a non-zero ID and readable first and last
    /// names. The first candidate where both names read wins; otherwise the one where most of them do, the smaller
    /// shift on a tie (so an object nothing reads for keeps the plain layout).
    /// </summary>
    public static int Detect(IMemory memory, ObjectLayout layout, nint address)
    {
        var shifts = layout.PersonBlockShifts;
        if (shifts.Count <= 1 || layout.PersonBlock is null) return shifts.Count == 0 ? 0 : shifts[0];

        int best = shifts[0], bestScore = -1;
        foreach (int shift in shifts)
        {
            int score = Score(memory, layout, address, shift);
            if (score == 2) return shift;
            if (score > bestScore) (best, bestScore) = (shift, score);
        }
        return best;
    }

    /// <summary>How many of the two names read as names under <paramref name="shift"/>; 0 when the ID is unset or unreadable.</summary>
    public static int Score(IMemory memory, ObjectLayout layout, nint address, int shift)
    {
        Span<byte> id = stackalloc byte[4];
        if (!memory.TryReadBytes(address + layout.At("personId", shift), id) || BitConverter.ToInt32(id) == 0) return 0;
        int Named(string field) => IsNameLike(FmText.ReadVia(memory, address + layout.At(field, shift), hops: 2)) ? 1 : 0;
        return Named("firstName") + Named("lastName");
    }

    /// <summary>Short, printable and with at least one letter: what a real name looks like and stray bytes rarely do.</summary>
    public static bool IsNameLike(string text) =>
        text.Length is > 0 and <= 64 && text.Any(char.IsLetter) && !text.Any(c => char.IsControl(c) || c == '�');
}
