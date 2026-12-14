using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>A live view over one db::ACTUAL_PLAYER object in game memory.</summary>
public sealed class Player
{
    private readonly IMemory _memory;
    private readonly ObjectGuard _guard;
    private readonly GameLayout _layout;

    public nint Address { get; }

    /// <summary>How far this object's person block is pushed along: 0 for most players, more for player-coaches.</summary>
    public int Shift { get; }

    /// <summary>The bytes this object takes up, including the extra block in front of a shifted person block.</summary>
    public int Size => _layout.Player.Size + Shift;

    /// <summary>False once this address holds something else (another save was loaded).</summary>
    public bool IsCurrent => _guard.IsCurrent;

    public FieldGroup Attributes { get; }
    public FieldGroup Positions { get; }
    public FieldGroup Personality { get; }

    public NumberField CurrentAbility { get; }
    public NumberField PotentialAbility { get; }
    public NumberField CurrentReputation { get; }
    public NumberField HomeReputation { get; }
    public NumberField WorldReputation { get; }
    public NumberField Height { get; }
    public NumberField Condition { get; }
    public NumberField MatchSharpness { get; }
    public NumberField Happiness { get; }

    /// <summary>All the 16-bit "number" fields, in display order.</summary>
    public IReadOnlyList<NumberField> Numbers { get; }

    /// <param name="shift">Where the person block sits (see <see cref="PersonBlock"/>); worked out from the names when null.</param>
    public Player(IMemory memory, GameLayout layout, nint address, int? shift = null)
    {
        _memory = memory;
        _layout = layout;
        Address = address;
        Shift = shift ?? PersonBlock.Detect(memory, layout.Player, address);

        // Writes are refused once this address stops holding the same player.
        _guard = ObjectGuard.Remember(memory, address, address + Field("personId"), address + Field("firstName"),
            address + Field("lastName"), address + Field("dateOfBirth"));
        memory = _guard;
        nint playingData = address + Field("playingData");
        Attributes = new FieldGroup(memory, playingData + layout.PlayingData["attributes"], layout.Attributes);
        Positions = new FieldGroup(memory, playingData + layout.PlayingData["positions"], layout.Positions);
        Personality = new FieldGroup(memory, address + Field("personality"), layout.Personality);

        CurrentAbility = new NumberField(memory, "Current Ability", address + Field("currentAbility"), 1, 200);
        PotentialAbility = new NumberField(memory, "Potential Ability", address + Field("potentialAbility"), 1, 200);
        CurrentReputation = new NumberField(memory, "Current Reputation", address + Field("currentReputation"), 0, 10000);
        HomeReputation = new NumberField(memory, "Home Reputation", address + Field("homeReputation"), 0, 10000);
        WorldReputation = new NumberField(memory, "World Reputation", address + Field("worldReputation"), 0, 10000);
        Height = new NumberField(memory, "Height (cm)", address + Field("height"), 140, 215);
        Condition = new NumberField(memory, "Fitness", address + Field("condition"), 0, 10000);
        MatchSharpness = new NumberField(memory, "Match Sharpness", address + Field("matchSharpness"), 0, 10000);
        Happiness = new NumberField(memory, "Happiness", address + Field("happiness"), 1, 20, oneByte: true);
        Numbers = [CurrentAbility, PotentialAbility, CurrentReputation, HomeReputation, WorldReputation, Height, Condition, MatchSharpness, Happiness];
    }

    /// <summary>The offset of a player field in this object.</summary>
    public int Field(string name) => _layout.Player.At(name, Shift);

    public int PersonId => _memory.Read<int>(Address + Field("personId"));

    // Person names: field -> name-table entry -> text (two hops).
    public string FirstName => FmText.ReadVia(_memory, Address + Field("firstName"), hops: 2);
    public string LastName => FmText.ReadVia(_memory, Address + Field("lastName"), hops: 2);
    public string FullName => $"{FirstName} {LastName}".Trim();

    public DateOnly? DateOfBirth => ReadDate(Address + Field("dateOfBirth"));

    /// <summary>The player's contract, or null when they have none (or an unusual kind, e.g. a loan record).</summary>
    public ContractView? Contract => ContractView.TryOpen(_memory, _layout, _guard, Address + Field("contract"));

    /// <summary>What the player is injured with right now; empty when fit.</summary>
    public List<InjuryView> Injuries => InjuryView.ReadAll(_memory, _layout, _guard, Address);

    /// <summary>player -> TEAM -> CLUB, or 0 for players without a club.</summary>
    public nint ClubAddress
    {
        get
        {
            nint team = FmText.Pointer(_memory, Address + Field("team"));
            return team == 0 ? 0 : FmText.Pointer(_memory, team + _layout.Team["club"]);
        }
    }

    public string ClubName
    {
        get
        {
            nint club = ClubAddress;
            return club == 0 ? "" : FmText.ReadVia(_memory, club + _layout.Club["name"]);
        }
    }

    public string NationName
    {
        get
        {
            nint nation = FmText.Pointer(_memory, Address + Field("nation"));
            return nation == 0 ? "" : FmText.ReadVia(_memory, nation + _layout.Nation["name"]);
        }
    }

    public int? AgeOn(DateOnly date)
    {
        if (DateOfBirth is not { } dob) return null;
        int age = date.Year - dob.Year;
        if (date < dob.AddYears(age)) age--;
        return age;
    }

    /// <summary>FM dates: uint16 day-of-year (1-based) + uint16 year. Year 1900 means "no date".</summary>
    private DateOnly? ReadDate(nint address)
    {
        ushort day = _memory.Read<ushort>(address);
        ushort year = _memory.Read<ushort>(address + 2);
        if (year is <= 1900 or > 2200 || day is < 1 or > 366) return null;
        return new DateOnly(year, 1, 1).AddDays(day - 1);
    }

    public override string ToString() => $"{FullName} (#{PersonId})";
}
