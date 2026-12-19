using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>
/// A live view over one db::FULL_CONTRACT (players and staff share it). Wages are stored per week in the game's base
/// currency (GBP) and shown to the user in the currency of the contract's club's nation (wage × rate).
/// </summary>
public sealed class ContractView
{
    /// <summary>Largest value the 16-bit wage field can hold sensibly (the biggest wage in a real save is ~30,000).</summary>
    public const int MaxBaseWage = 60000;

    private readonly IMemory _memory;
    private readonly GameLayout _layout;

    public nint Address { get; }
    public string CurrencySymbol { get; } = "£";
    public string CurrencyName { get; } = "Pound";

    /// <summary>Base currency → display currency, e.g. 1.164 for the Euro.</summary>
    public double Rate { get; } = 1.0;

    /// <summary>Opens the contract at <paramref name="address"/> if it really is a FULL_CONTRACT (checked by RTTI), else null.</summary>
    public static ContractView? TryOpen(IMemory memory, GameLayout layout, nint address)
    {
        if (address == 0 || Rtti.GetClassName(memory, address) != layout.Contract.ClassName) return null;
        return new ContractView(memory, layout, address);
    }

    /// <summary>
    /// Opens the contract an owner points to at <paramref name="pointerField"/>. Writes are refused once the owner has
    /// been replaced or points to another contract.
    /// </summary>
    public static ContractView? TryOpen(IMemory memory, GameLayout layout, ObjectGuard owner, nint pointerField)
    {
        nint address = FmText.Pointer(memory, pointerField);
        var guard = new ObjectGuard(memory, () => owner.IsCurrent
            && FmText.Pointer(memory, pointerField) == address
            && Rtti.GetClassName(memory, address) == layout.Contract.ClassName);
        return TryOpen(guard, layout, address);
    }

    /// <summary>Opens without checking the class (for tests and callers that already know).</summary>
    public ContractView(IMemory memory, GameLayout layout, nint address)
    {
        _memory = memory;
        _layout = layout;
        Address = address;

        // contract -> TEAM -> CLUB -> NATION -> CURRENCY_RECORD
        nint team = FmText.Pointer(memory, address + layout.Contract["team"]);
        nint club = team == 0 ? 0 : FmText.Pointer(memory, team + layout.Team["club"]);
        nint nation = club == 0 ? 0 : FmText.Pointer(memory, club + layout.Club["nation"]);
        var currency = CurrencyInfo.Preferred ?? CurrencyInfo.FromNation(memory, layout, nation);
        Rate = currency.Rate;
        CurrencySymbol = currency.Symbol;
        CurrencyName = currency.Name;
    }

    /// <summary>Weekly wage in the game's base currency (what is actually stored).</summary>
    public int BaseWage
    {
        get => _memory.Read<ushort>(Address + _layout.Contract["wage"]);
        set => _memory.Write(Address + _layout.Contract["wage"], (ushort)Math.Clamp(value, 0, MaxBaseWage));
    }

    /// <summary>
    /// Converts an amount in the display currency to the stored base currency, clamped to [0, <paramref name="max"/>].
    /// Clamps as a double first: casting an out-of-range double to int wraps to a negative number, which would store 0.
    /// </summary>
    private int ToBase(double shown, int max)
    {
        double rate = Rate > 0 ? Rate : 1;
        double based = Math.Round(Math.Max(0, shown) / rate);
        return (int)Math.Min(based, max);
    }

    /// <summary>Weekly wage in the display currency (what FM shows).</summary>
    public int Wage
    {
        get => (int)Math.Round(BaseWage * Rate);
        set => BaseWage = ToBase(value, MaxBaseWage);
    }

    public DateOnly? Expiry => ReadDate(_layout.Contract["expiryDay"], _layout.Contract["expiryYear"]);

    public void SetExpiry(DateOnly date)
    {
        _memory.Write(Address + _layout.Contract["expiryDay"], (ushort)date.DayOfYear);
        _memory.Write(Address + _layout.Contract["expiryYear"], (ushort)date.Year);
    }

    // ---- Leaving at the end of the contract ------------------------------------------------------

    /// <summary>Flag bits at contract "flags" (+0x28): the person leaves when the contract runs out.</summary>
    private const uint LeavingBit = 0x40000;

    /// <summary>Set together with <see cref="LeavingBit"/> for most clubs run by the game, and never without it.</summary>
    private const uint LeavingCompanionBit = 0x10;

    /// <summary>False when the layout does not know where the contract flags are.</summary>
    public bool CanEditLeaving => _layout.Contract.Fields.ContainsKey("flags");

    /// <summary>FM's "leaving at end of contract" status.</summary>
    public bool LeavingAtEnd
    {
        get => CanEditLeaving && ((Flags & LeavingBit) != 0 || LeavingEntry is not null);
        set
        {
            if (!CanEditLeaving) throw new InvalidOperationException("The contract flags are not mapped for this game version.");
            WriteFlags(value ? Flags | LeavingBit : Flags & ~(LeavingBit | LeavingCompanionBit));
            while (!value && LeavingEntry is { } entry) RemoveAddon(entry);
        }
    }

    /// <summary>The same decision is also kept as an entry in the clause list; clearing only the flag left the person leaving.</summary>
    private ContractAddon? LeavingEntry => AllAddons.FirstOrDefault(a => (ushort)a.Type == ContractAddon.LeavingMarker);

    private uint Flags => _memory.Read<uint>(Address + _layout.Contract["flags"]);

    /// <summary>Writes only the bytes that differ: the rest of the flags belong to the game.</summary>
    private void WriteFlags(uint wanted)
    {
        uint now = Flags;
        for (int i = 0; i < 4; i++)
        {
            byte b = (byte)(wanted >> (i * 8));
            if (b != (byte)(now >> (i * 8))) _memory.Write(Address + _layout.Contract["flags"] + i, b);
        }
    }

    /// <summary>The raw values that Revert needs.</summary>
    public ContractState Snapshot() => new(
        _memory.Read<ushort>(Address + _layout.Contract["wage"]),
        _memory.Read<ushort>(Address + _layout.Contract["expiryDay"]),
        _memory.Read<ushort>(Address + _layout.Contract["expiryYear"]),
        ReadAddonBytes(),
        CanEditLeaving ? Flags & (LeavingBit | LeavingCompanionBit) : 0);

    public void Restore(ContractState saved)
    {
        _memory.Write(Address + _layout.Contract["wage"], saved.Wage);
        _memory.Write(Address + _layout.Contract["expiryDay"], saved.Day);
        _memory.Write(Address + _layout.Contract["expiryYear"], saved.Year);
        RestoreAddonBytes(saved.Addons);
        if (CanEditLeaving) WriteFlags((Flags & ~(LeavingBit | LeavingCompanionBit)) | saved.LeavingFlags);
    }

    // ---- Bonuses and clauses ---------------------------------------------------------------------

    private const int AddonSize = 8;
    private const int MaxAddons = 24;

    /// <summary>Address of the addon list and how many entries it holds, or null when this contract has none.</summary>
    private (nint Start, int Count)? AddonList()
    {
        if (!_layout.Contract.Fields.TryGetValue("addons", out int offset)) return null;
        nint start = FmText.Pointer(_memory, Address + offset);
        nint end = FmText.Pointer(_memory, Address + offset + 8);
        long bytes = end - start;
        if (start == 0 || bytes <= 0 || bytes % AddonSize != 0 || bytes / AddonSize > MaxAddons) return null;
        return (start, (int)(bytes / AddonSize));
    }

    /// <summary>The bonuses and clauses the editor understands; entries of unknown types are left out.</summary>
    public IReadOnlyList<ContractAddon> Addons => AllAddons.Where(a => ContractAddon.IsKnown((ushort)a.Type)).ToList();

    /// <summary>Every bonus and clause, including kinds the editor cannot name.</summary>
    public IReadOnlyList<ContractAddon> AllAddons
    {
        get
        {
            if (AddonList() is not { } list) return [];
            var bytes = new byte[list.Count * AddonSize];
            if (!_memory.TryReadBytes(list.Start, bytes)) return [];
            var result = new List<ContractAddon>();
            for (int i = 0; i < list.Count; i++)
            {
                ushort type = BitConverter.ToUInt16(bytes, i * AddonSize + 6);
                result.Add(new ContractAddon(i, (AddonType)type, BitConverter.ToInt32(bytes, i * AddonSize), BitConverter.ToUInt16(bytes, i * AddonSize + 4)));
            }
            return result;
        }
    }

    /// <summary>A raw 32-bit value at an offset of the contract (for research on unnamed fields).</summary>
    public int Extra(int offset) => _memory.Read<int>(Address + offset);

    /// <summary>Raw bytes of the second list (+0x80..), 16-byte entries (for research).</summary>
    public byte[] RawSecondList()
    {
        nint start = FmText.Pointer(_memory, Address + 0x80);
        nint end = FmText.Pointer(_memory, Address + 0x88);
        long bytes = end - start;
        if (start == 0 || bytes <= 0 || bytes > 16 * 32) return [];
        var buffer = new byte[bytes];
        return _memory.TryReadBytes(start, buffer) ? buffer : [];
    }

    /// <summary>Every entry of the addon list, including kinds the editor does not understand (for research).</summary>
    public IReadOnlyList<(int Index, ushort Type, int Amount, ushort Param)> RawAddons()
    {
        if (AddonList() is not { } list) return [];
        var bytes = new byte[list.Count * AddonSize];
        if (!_memory.TryReadBytes(list.Start, bytes)) return [];
        return Enumerable.Range(0, list.Count)
            .Select(i => (i, BitConverter.ToUInt16(bytes, i * AddonSize + 6), BitConverter.ToInt32(bytes, i * AddonSize), BitConverter.ToUInt16(bytes, i * AddonSize + 4)))
            .ToList();
    }

    /// <summary>Money in the display currency (rounded; FM rounds again when it shows it).</summary>
    public long ToDisplay(int baseAmount) => (long)Math.Round(baseAmount * Rate);

    /// <summary>Sets the amount of one addon. <paramref name="value"/> is in the display currency for money, a percentage otherwise.</summary>
    public void SetAddon(ContractAddon addon, long value)
    {
        if (AddonList() is not { } list || addon.Index >= list.Count) throw new InvalidOperationException("The contract's bonuses moved; reopen the person.");
        nint entry = list.Start + addon.Index * AddonSize;
        if (_memory.Read<ushort>(entry + 6) != (ushort)addon.Type) throw new InvalidOperationException("The contract's bonuses changed; reopen the person.");

        var memory = ListMemory();
        if (addon.Unit == AddonUnit.Percent)
            memory.Write(entry + 4, (ushort)Math.Clamp(value, 0, 100));
        else if (addon.Unit == AddonUnit.Money)
            memory.Write(entry, ToBase(value, addon.MaxBase));
        else
            throw new InvalidOperationException("The editor does not know what this clause's value means.");
    }

    /// <summary>
    /// Entries that fit in the list without more memory. The game owns that memory, so the list is never made larger:
    /// with no room left, a new clause has to take the place of an existing one.
    /// </summary>
    public int FreeAddonSlots
    {
        get
        {
            if (AddonPointers() is not { } p || p.Start == 0) return 0;
            long used = p.End - p.Start, room = p.Capacity - p.Start;
            if (used < 0 || room < used || used % AddonSize != 0 || room % AddonSize != 0 || room / AddonSize > 64) return 0;
            return (int)Math.Min((room - used) / AddonSize, MaxAddons - used / AddonSize);
        }
    }

    /// <summary>
    /// Adds a bonus or clause, in a free slot or in place of <paramref name="replace"/>.
    /// <paramref name="value"/> is in the display currency for money, a percentage otherwise.
    /// </summary>
    public void AddAddon(AddonType type, long value, ContractAddon? replace = null)
    {
        if (!ContractAddon.Addable.Contains(type)) throw new InvalidOperationException("This kind of clause cannot be added.");
        var all = AllAddons;
        if (all.Any(a => a.Type == type && a.Index != replace?.Index)) throw new InvalidOperationException("The contract already has this clause; change its value instead.");

        var fresh = new ContractAddon(0, type, -1, 0xFFFF);
        var entry = new byte[AddonSize];
        BitConverter.GetBytes(fresh.Unit == AddonUnit.Money ? ToBase(value, fresh.MaxBase) : -1).CopyTo(entry, 0);
        BitConverter.GetBytes(fresh.Unit == AddonUnit.Percent ? (ushort)Math.Clamp(value, 0, 100) : (ushort)0xFFFF).CopyTo(entry, 4);
        BitConverter.GetBytes((ushort)type).CopyTo(entry, 6);

        if (replace is not null)
        {
            WriteList(CheckedEntry(replace, all), entry);
            return;
        }
        if (FreeAddonSlots < 1 || AddonPointers() is not { } p) throw new InvalidOperationException("The contract has no free slot; choose a clause to replace.");
        WriteList(p.End, entry);                                                        // the entry first,
        WriteList(Address + _layout.Contract["addons"] + 8, BitConverter.GetBytes((long)(p.End + AddonSize))); // then make it count
    }

    /// <summary>Takes a bonus or clause off the contract; its slot can be used again.</summary>
    public void RemoveAddon(ContractAddon addon)
    {
        var all = AllAddons;
        nint at = CheckedEntry(addon, all);
        if (AddonPointers() is not { } p) return;
        int tail = (int)(p.End - at) - AddonSize;
        if (tail > 0) WriteList(at, _memory.ReadBytes(at + AddonSize, tail));           // close the gap
        WriteList(Address + _layout.Contract["addons"] + 8, BitConverter.GetBytes((long)(p.End - AddonSize)));
    }

    /// <summary>Address of an entry, after checking that it is still the one the caller saw.</summary>
    private nint CheckedEntry(ContractAddon addon, IReadOnlyList<ContractAddon> all)
    {
        if (AddonList() is not { } list || addon.Index >= all.Count || all[addon.Index] != addon)
            throw new InvalidOperationException("The contract's bonuses changed; reopen the person.");
        return list.Start + addon.Index * AddonSize;
    }

    /// <summary>The raw begin, end and end-of-capacity pointers of the addon list.</summary>
    private (nint Start, nint End, nint Capacity)? AddonPointers()
    {
        if (!_layout.Contract.Fields.TryGetValue("addons", out int offset)) return null;
        return (FmText.Pointer(_memory, Address + offset), FmText.Pointer(_memory, Address + offset + 8), FmText.Pointer(_memory, Address + offset + 16));
    }

    /// <summary>Memory for writes to the list: they, and undoing them, are refused once the game has moved the list.</summary>
    private ObjectGuard ListMemory()
    {
        var now = AddonPointers();
        return ObjectGuard.Narrow(_memory, () => AddonPointers() is { } p && p.Start == now?.Start && p.Capacity == now?.Capacity);
    }

    private void WriteList(nint address, byte[] data)
    {
        if (!ListMemory().TryWriteBytes(address, data)) throw new MemoryAccessException($"Write of {data.Length} bytes at 0x{address:X} failed.");
    }

    /// <summary>The raw addon list, for Revert and undo.</summary>
    private byte[]? ReadAddonBytes()
    {
        if (AddonPointers() is { Start: not 0 } p && p.Start == p.End) return [];   // a list with room, but nothing in it
        if (AddonList() is not { } list) return null;
        var bytes = new byte[list.Count * AddonSize];
        return _memory.TryReadBytes(list.Start, bytes) ? bytes : null;
    }

    private void RestoreAddonBytes(byte[]? saved)
    {
        if (saved is null || AddonPointers() is not { } p || p.Start == 0) return;

        // Clauses were added or removed: put the whole list back, if it still fits where the list is now.
        if (p.End - p.Start != saved.Length)
        {
            if (p.Capacity - p.Start < saved.Length || p.Capacity - p.Start > 64 * AddonSize || p.End < p.Start) return;
            if (saved.Length > 0) WriteList(p.Start, saved);
            WriteList(Address + _layout.Contract["addons"] + 8, BitConverter.GetBytes((long)(p.Start + saved.Length)));
            return;
        }
        if (AddonList() is not { } list) return;
        var now = new byte[saved.Length];
        if (!_memory.TryReadBytes(list.Start, now)) return;
        if (!now.AsSpan().SequenceEqual(saved)) WriteList(list.Start, saved);
    }

    /// <summary>Day-of-year is in the low 9 bits (upper bits are flags on some dates). Year 1900 = no date.</summary>
    private DateOnly? ReadDate(int dayOffset, int yearOffset)
    {
        int day = _memory.Read<ushort>(Address + dayOffset) & 0x1FF;
        int year = _memory.Read<ushort>(Address + yearOffset);
        if (year is <= 1900 or > 2200 || day is < 1 or > 366) return null;
        return new DateOnly(year, 1, 1).AddDays(day - 1);
    }
}
public readonly record struct ContractState(ushort Wage, ushort Day, ushort Year, byte[]? Addons, uint LeavingFlags = 0);
