namespace FmEditor.App;

/// <summary>"1 item", "2 items".</summary>
public static class Plural
{
    public static string Of(int count, string one, string? many = null) => $"{count:N0} {(count == 1 ? one : many ?? one + "s")}";
}
