namespace FmEditor.Game;

/// <summary>
/// Men's and women's football share one database, so lists need a gender to filter on. One bit of the person part's
/// flags byte (player +0x2A1, staff +0x119) is set for women. Found by splitting known women from known men, then
/// checked against names across all 83k players.
/// </summary>
public static class Gender
{
    public const byte FemaleBit = 0x10;

    public static bool IsFemale(byte flags) => (flags & FemaleBit) != 0;

    public static string Label(bool isFemale) => isFemale ? "F" : "M";
}
