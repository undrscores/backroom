using FmEditor.Game;
using FmEditor.Memory;
using Xunit;

namespace FmEditor.Tests;

/// <summary>
/// Milou Lont's real contract bytes (FM27 0.9.2562.0): FM showed "€150 p/w, 30/6/2028".
/// The game stores £129 and converts with the Euro rate 1.164 held in the nation's currency record.
/// </summary>
public class ContractTests
{
    private const long ContractAt = 0x1000, TeamAt = 0x2000, ClubAt = 0x3000, NationAt = 0x4000, CurrencyAt = 0x5000, SymbolAt = 0x6000, NameAt = 0x6100;

    private static ContractView Build(out FakeMemory mem, out GameLayout layout)
    {
        layout = GameLayout.Load(GameLayout.FindLayoutFile("0.9.2562.0")!);
        mem = new FakeMemory();

        var contract = mem.Map((nint)ContractAt, 0x100);
        BitConverter.GetBytes((ushort)129).CopyTo(contract, layout.Contract["wage"]);               // wage, £ per week
        Convert.FromHexString("B600EC07").CopyTo(contract, layout.Contract["expiryDay"]);           // day 182 of 2028
        Convert.FromHexString("BB1AEA07").CopyTo(contract, layout.Contract["startDate"]);           // day 187 (+flags) of 2026

        mem.Map((nint)TeamAt, 0x100);
        mem.Map((nint)ClubAt, 0x300);
        mem.Map((nint)NationAt, 0x200);
        mem.Map((nint)CurrencyAt, 0x100);
        mem.WritePointer((nint)(ContractAt + layout.Contract["team"]), (nint)TeamAt);
        mem.WritePointer((nint)(TeamAt + layout.Team["club"]), (nint)ClubAt);
        mem.WritePointer((nint)(ClubAt + layout.Club["nation"]), (nint)NationAt);
        mem.WritePointer((nint)(NationAt + layout.Nation["currency"]), (nint)CurrencyAt);

        // Currency record: pointers to { int32 len; utf8 } strings and the rate as a float.
        mem.WritePointer((nint)(CurrencyAt + layout.Currency["symbol"]), (nint)SymbolAt);
        mem.WritePointer((nint)(CurrencyAt + layout.Currency["name"]), (nint)NameAt);
        mem.WriteLengthPrefixed((nint)SymbolAt, "€");
        mem.WriteLengthPrefixed((nint)NameAt, "Euro");
        mem.Write((nint)(CurrencyAt + layout.Currency["rate"]), 1.164f);

        return new ContractView(mem, layout, (nint)ContractAt);
    }

    [Fact]
    public void Shows_what_fm_showed()
    {
        var c = Build(out _, out _);
        Assert.Equal("€", c.CurrencySymbol);
        Assert.Equal(129, c.BaseWage);
        Assert.Equal(150, c.Wage);
        Assert.Equal(new DateOnly(2028, 6, 30), c.Expiry);
    }

    [Fact]
    public void Setting_the_wage_converts_back_to_the_base_currency()
    {
        var c = Build(out _, out _);
        c.Wage = 3000;                       // €3,000 -> £2,577
        Assert.Equal(2577, c.BaseWage);
        Assert.Equal(3000, c.Wage);

        c.Wage = 10_000_000;                 // clamped to what a 16-bit field can sensibly hold
        Assert.Equal(ContractView.MaxBaseWage, c.BaseWage);
    }

    [Fact]
    public void Setting_the_expiry_writes_day_of_year_and_year()
    {
        var c = Build(out var mem, out var layout);
        c.SetExpiry(new DateOnly(2030, 7, 1));
        Assert.Equal(new DateOnly(2030, 7, 1), c.Expiry);
        Assert.Equal((ushort)182, mem.Read<ushort>((nint)(ContractAt + layout.Contract["expiryDay"])));
        Assert.Equal((ushort)2030, mem.Read<ushort>((nint)(ContractAt + layout.Contract["expiryYear"])));
    }

    [Fact]
    public void Snapshot_and_restore_put_back_the_original_values()
    {
        var c = Build(out _, out _);
        var original = c.Snapshot();
        c.Wage = 999;
        c.SetExpiry(new DateOnly(2035, 1, 1));
        c.Restore(original);
        Assert.Equal(150, c.Wage);
        Assert.Equal(new DateOnly(2028, 6, 30), c.Expiry);
    }


    /// <summary>Astrid Partheen's real addon list: appearance fee 30, relegation drop 30%, yearly rise 5%, a wage clause.</summary>
    private static ContractView WithAddons(out FakeMemory mem)
    {
        var c = Build(out mem, out var layout);
        const long ListAt = 0x7000;
        var list = mem.Map((nint)ListAt, 0x40);
        void Entry(int i, int amount, ushort param, ushort type)
        {
            BitConverter.GetBytes(amount).CopyTo(list, i * 8);
            BitConverter.GetBytes(param).CopyTo(list, i * 8 + 4);
            BitConverter.GetBytes(type).CopyTo(list, i * 8 + 6);
        }
        Entry(0, -1, 30, 0x0F);        // relegation wage drop 30%
        Entry(1, 30, 0xFFFF, 0x20);    // appearance fee £30
        Entry(2, -1, 5, 0x03);         // yearly wage rise 5%
        Entry(3, 162, 15, 0x0D);       // £162 after 15 league games
        Entry(4, 7, 0, 0x7777);        // a kind we don't know
        Entry(5, 105030, 0xFFFF, 0x00); // minimum fee release clause (Clara Wibaut: shown as 120K)
        mem.WritePointer((nint)(ContractAt + layout.Contract["addons"]), (nint)ListAt);
        mem.WritePointer((nint)(ContractAt + layout.Contract["addons"] + 8), (nint)(ListAt + 6 * 8));
        return c;
    }

    [Fact]
    public void Reads_bonuses_and_clauses_and_skips_unknown_kinds()
    {
        var c = WithAddons(out _);
        Assert.Equal(5, c.Addons.Count);
        var fee = c.Addons.Single(a => a.Type == AddonType.AppearanceFee);
        Assert.Equal(30, fee.Amount);
        Assert.Equal(35, c.ToDisplay(fee.Amount));   // £30 x 1.164 = €35, as FM showed
        Assert.Equal(30, c.Addons.Single(a => a.Type == AddonType.RelegationWageDrop).Param);
    }

    [Fact]
    public void Editing_a_bonus_writes_the_base_currency_and_a_percentage_writes_the_param()
    {
        var c = WithAddons(out _);
        c.SetAddon(c.Addons.Single(a => a.Type == AddonType.AppearanceFee), 70);   // €70 -> £60
        c.SetAddon(c.Addons.Single(a => a.Type == AddonType.YearlyWageRise), 9);
        c.SetAddon(c.Addons.Single(a => a.Type == AddonType.RelegationWageDrop), 500);   // clamped to 100%
        Assert.Equal(60, c.Addons.Single(a => a.Type == AddonType.AppearanceFee).Amount);
        Assert.Equal(9, c.Addons.Single(a => a.Type == AddonType.YearlyWageRise).Param);
        Assert.Equal(100, c.Addons.Single(a => a.Type == AddonType.RelegationWageDrop).Param);
        c.SetAddon(c.Addons.Single(a => a.Type == AddonType.MinimumFeeReleaseClause), 5_000_000);   // millions are fine
        Assert.Equal(4_295_533, c.Addons.Single(a => a.Type == AddonType.MinimumFeeReleaseClause).Amount);
    }

    [Fact]
    public void Restore_puts_the_bonuses_back()
    {
        var c = WithAddons(out _);
        var saved = c.Snapshot();
        c.SetAddon(c.Addons.Single(a => a.Type == AddonType.YearlyWageRise), 9);
        c.Restore(saved);
        Assert.Equal(5, c.Addons.Single(a => a.Type == AddonType.YearlyWageRise).Param);
    }

    [Fact]
    public void A_contract_without_a_list_has_no_bonuses()
    {
        var c = Build(out _, out _);
        Assert.Empty(c.Addons);
    }
    [Fact]
    public void Unknown_currency_falls_back_to_the_base_currency()
    {
        var c = Build(out var mem, out var layout);
        mem.WritePointer((nint)(NationAt + layout.Nation["currency"]), 0);
        var plain = new ContractView(mem, layout, (nint)ContractAt);
        Assert.Equal("£", plain.CurrencySymbol);
        Assert.Equal(129, plain.Wage);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(2_000_000_000)]
    public void An_absurdly_large_wage_caps_at_the_maximum_instead_of_wrapping_to_zero(int shown)
    {
        var c = Build(out _, out _);
        c.Wage = shown;
        Assert.Equal(ContractView.MaxBaseWage, c.BaseWage);
    }

    [Fact]
    public void A_negative_wage_becomes_zero()
    {
        var c = Build(out _, out _);
        c.Wage = -500;
        Assert.Equal(0, c.BaseWage);
    }
}
