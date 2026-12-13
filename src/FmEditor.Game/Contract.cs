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

    /// <summary>The three raw values that Revert needs.</summary>
    public ContractState Snapshot() => new(
        _memory.Read<ushort>(Address + _layout.Contract["wage"]),
        _memory.Read<ushort>(Address + _layout.Contract["expiryDay"]),
        _memory.Read<ushort>(Address + _layout.Contract["expiryYear"]),
        ReadAddonBytes());

    public void Restore(ContractState saved)
    {
        _memory.Write(Address + _layout.Contract["wage"], saved.Wage);
        _memory.Write(Address + _layout.Contract["expiryDay"], saved.Day);
        _memory.Write(Address + _layout.Contract["expiryYear"], saved.Year);
        RestoreAddonBytes(saved.Addons);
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
    public IReadOnlyList<ContractAddon> Addons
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
                if (!ContractAddon.IsKnown(type)) continue;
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

        if (addon.Unit == AddonUnit.Percent)
            _memory.Write(entry + 4, (ushort)Math.Clamp(value, 0, 100));
        else
            _memory.Write(entry, ToBase(value, addon.MaxBase));
    }

    /// <summary>The raw addon list, for Revert and undo.</summary>
    private byte[]? ReadAddonBytes()
    {
        if (AddonList() is not { } list) return null;
        var bytes = new byte[list.Count * AddonSize];
        return _memory.TryReadBytes(list.Start, bytes) ? bytes : null;
    }

    private void RestoreAddonBytes(byte[]? saved)
    {
        if (saved is null || AddonList() is not { } list || list.Count * AddonSize != saved.Length) return;
        var now = new byte[saved.Length];
        if (!_memory.TryReadBytes(list.Start, now)) return;
        // Only put back values, and only where the entry is still the same kind.
        for (int i = 0; i < list.Count; i++)
        {
            int at = i * AddonSize;
            if (BitConverter.ToUInt16(now, at + 6) != BitConverter.ToUInt16(saved, at + 6)) continue;
            _memory.TryWriteBytes(list.Start + at, saved.AsSpan(at, 6));
        }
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
public readonly record struct ContractState(ushort Wage, ushort Day, ushort Year, byte[]? Addons);
