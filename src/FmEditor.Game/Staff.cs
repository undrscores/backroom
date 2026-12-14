using System.Collections.Concurrent;
using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>
/// A live view over one staff member / non-player (coach, scout, physio, director...). In memory this is a
/// 0x240-byte object that starts 8 bytes before its embedded db::NON_PLAYING_DATA and contains the same
/// person part as a player (names, nation, birth date) at +0x100.
/// </summary>
public sealed class Staff
{
    private readonly IMemory _memory;
    private readonly ObjectGuard _guard;
    private readonly GameLayout _layout;

    public nint Address { get; }

    /// <summary>How far this object's person block is pushed along: 0 for most staff, more for the human manager.</summary>
    public int Shift { get; }

    /// <summary>The bytes this object takes up, including the extra block in front of a shifted person block.</summary>
    public int Size => _layout.Staff.Size + Shift;

    /// <summary>False once this address holds something else (another save was loaded).</summary>
    public bool IsCurrent => _guard.IsCurrent;

    /// <summary>
    /// 26 staff attributes (stored ×5) plus Determination at position 13. The unnamed ones never appear in FM's UI.
    /// This group starts at the same address as <see cref="Tendencies"/> and spans both blocks (52 bytes),
    /// so <c>Attributes.ReadAll()</c> is a complete snapshot of the staff's rated values.
    /// </summary>
    public FieldGroup Attributes { get; }

    /// <summary>The 26 bytes (mostly 1–20) that precede the attributes. Names are not mapped yet.</summary>
    public FieldGroup Tendencies { get; }

    /// <summary>
    /// Personality (8 values, 1–20): Adaptability first, Ambition second. Same layout as a player's.
    /// Confirmed on Milou Lont: Ambition 2 shows as "Unambitious", Adaptability 12 as "Good".
    /// </summary>
    public FieldGroup Personality { get; }

    /// <summary>Current, home and world reputation (0-10000), the same trio and order as a player's.</summary>
    public IReadOnlyList<NumberField> Numbers { get; }

    /// <param name="shift">Where the person block sits (see <see cref="PersonBlock"/>); worked out from the names when null.</param>
    public Staff(IMemory memory, GameLayout layout, nint address, int? shift = null)
    {
        _memory = memory;
        _layout = layout;
        Address = address;
        Shift = shift ?? PersonBlock.Detect(memory, layout.Staff, address);
        // Staff have no class pointer at +0; the embedded NON_PLAYING_DATA's one identifies them with the ID and names.
        _guard = ObjectGuard.Remember(memory, address + Field("nonPlayingData"), address + Field("personId"),
            address + Field("firstName"), address + Field("lastName"), address + Field("dateOfBirth"));
        memory = _guard;
        nint block = address + Field("nonPlayingData") + layout.NonPlayingData["attributes"];
        Attributes = new FieldGroup(memory, block, layout.StaffAttributes);
        Tendencies = new FieldGroup(memory, block, layout.StaffTendencies);
        Personality = new FieldGroup(memory, address + Field("personality"), layout.Personality);
        Numbers =
        [
            new NumberField(memory, "Current Reputation", address + Field("currentReputation"), 0, 10000),
            new NumberField(memory, "Home Reputation", address + Field("homeReputation"), 0, 10000),
            new NumberField(memory, "World Reputation", address + Field("worldReputation"), 0, 10000),
        ];
    }

    /// <summary>The offset of a staff field in this object.</summary>
    public int Field(string name) => _layout.Staff.At(name, Shift);

    public int PersonId => _memory.Read<int>(Address + Field("personId"));

    /// <summary>Which stored block an attribute lives in: personality (Adaptability), tendency bytes (Authority, Working With Youngsters) or the attribute block.</summary>
    public FieldGroup GroupFor(string name) =>
        Personality.Layout.Fields.ContainsKey(name) ? Personality
        : Tendencies.Layout.Fields.ContainsKey(name) ? Tendencies
        : Attributes;

    /// <summary>The staff member's contract, or null when they have none.</summary>
    public ContractView? Contract => ContractView.TryOpen(_memory, _layout, _guard, Address + Field("contract"));
    public string FirstName => FmText.ReadVia(_memory, Address + Field("firstName"), hops: 2);
    public string LastName => FmText.ReadVia(_memory, Address + Field("lastName"), hops: 2);
    public string FullName => $"{FirstName} {LastName}".Trim();

    public override string ToString() => $"{FullName} (#{PersonId})";
}

public sealed record StaffSummary(Staff Staff, int PersonId, string Name, string Nation, DateOnly? DateOfBirth)
{
    /// <summary>The club their contract is with; empty for staff without a job.</summary>
    public string Club { get; init; } = "";

    public bool IsFemale { get; init; }

    public int? AgeOn(DateOnly date)
    {
        if (DateOfBirth is not { } dob) return null;
        int age = date.Year - dob.Year;
        if (date < dob.AddYears(age)) age--;
        return age;
    }
}

/// <summary>Builds staff rows with one read per object and cached shared strings (see <see cref="PlayerIndex"/>).</summary>
public static class StaffIndex
{
    public static List<StaffSummary> Build(IMemory memory, GameLayout layout, IReadOnlyList<Staff> staff, nint contractVtable = 0)
    {
        var s = layout.Staff;
        var strings = new ConcurrentDictionary<nint, string>();
        string Cached(nint address) => address == 0 ? "" : strings.GetOrAdd(address, a => FmText.ReadVia(memory, a, 1));

        var result = new StaffSummary?[staff.Count];
        Parallel.For(0, staff.Count, () => new byte[s.Size + s.MaxShift], (i, _, buf) =>
        {
            // The human manager is bigger: his person block (names, contract...) sits Shift bytes further on.
            if (!memory.TryReadBytes(staff[i].Address, buf.AsSpan(0, staff[i].Size))) return buf;
            int F(string field) => staff[i].Field(field);
            nint Ptr(int offset) => (nint)BitConverter.ToInt64(buf, offset);

            string name = $"{Cached(Ptr(F("firstName")))} {Cached(Ptr(F("lastName")))}".Trim();
            nint nation = Ptr(F("nation"));
            string nationName = nation == 0 ? "" : Cached(nation + layout.Nation["name"]);

            ushort day = BitConverter.ToUInt16(buf, F("dateOfBirth"));
            ushort year = BitConverter.ToUInt16(buf, F("dateOfBirth") + 2);
            DateOnly? dob = year is > 1900 and < 2200 && day is >= 1 and <= 366 ? new DateOnly(year, 1, 1).AddDays(day - 1) : null;

            string club = "";
            nint contract = Ptr(F("contract"));
            if (contract != 0 && (contractVtable == 0 || FmText.Pointer(memory, contract) == contractVtable))
            {
                nint team = FmText.Pointer(memory, contract + layout.Contract["team"]);
                nint clubAddress = team == 0 ? 0 : FmText.Pointer(memory, team + layout.Team["club"]);
                if (clubAddress != 0) club = Cached(clubAddress + layout.Club["name"]);
            }

            result[i] = new StaffSummary(staff[i], BitConverter.ToInt32(buf, F("personId")), name, nationName, dob)
            {
                Club = club,
                IsFemale = Gender.IsFemale(buf[F("genderFlags")]),
            };
            return buf;
        }, _ => { });

        return result.Where(r => r is not null && r.Name.Length > 0).ToList()!;
    }
}
