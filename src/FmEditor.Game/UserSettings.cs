using System.Text.Json;

namespace FmEditor.Game;

/// <summary>The pages of the player and staff editor. Numbers is ability for players and reputation for staff.</summary>
public enum EditorPage { Attributes, Numbers, Contract, Personality }

/// <summary>What the editor remembers between runs.</summary>
public sealed class UserSettings
{
    public string? Currency { get; set; }
    public bool AutoAttach { get; set; } = true;
    public string MyClub { get; set; } = "";
    public bool RecordPlayerHistory { get; set; }

    /// <summary>Shows editing that is less important or less proven (contract bonuses and clauses).</summary>
    public bool Experimental { get; set; }

    /// <summary>"personId|name": the name guards against the ID belonging to somebody else in another database.</summary>
    public HashSet<string> PlayerShortlist { get; set; } = [];
    public HashSet<string> StaffShortlist { get; set; } = [];

    /// <summary>Name of the colour scheme.</summary>
    public string Theme { get; set; } = "Backroom Dark";

    public string Mode { get; set; } = "Players";
    /// <summary>Filter boxes by name; anything missing keeps its default.</summary>
    public Dictionary<string, string> Filters { get; set; } = [];
    /// <summary>List name → sorted column and direction.</summary>
    public Dictionary<string, SortChoice> Sorting { get; set; } = [];

    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    /// <summary>Window position; null until first saved.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
    /// <summary>Interface scale, 1 = normal.</summary>
    public double Zoom { get; set; } = 1;

    public double ListWidth { get; set; }
    /// <summary>"List:Header" of columns the user switched off.</summary>
    public HashSet<string> HiddenColumns { get; set; } = [];
    /// <summary>Which page of the player and staff editor was open.</summary>
    public EditorPage EditorPage { get; set; }
    /// <summary>Attribute filters as "Name:minimum".</summary>
    public List<string> AttributeFilters { get; set; } = [];

    /// <summary>Named filter combinations the user saved.</summary>
    public Dictionary<string, FilterPreset> Presets { get; set; } = [];

    /// <summary>Saved sets of attributes, positions and personality that can be applied to any player.</summary>
    public Dictionary<string, PlayerTemplate> Templates { get; set; } = [];

    /// <summary>Locked values, kept between sessions. They are put back when the same person (ID and name) is found again.</summary>
    public List<SavedFreeze> Freezes { get; set; } = [];

    public static string Key(int personId, string name) => $"{personId}|{name}";

    /// <summary>%APPDATA%\FM27LiveEditor, or FMEDITOR_SETTINGS_DIR for automated checks.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("FMEDITOR_SETTINGS_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FM27LiveEditor");

    /// <summary>
    /// Never fails: a missing or damaged file just means default settings. A damaged file is kept as
    /// settings.json.bad so the next save doesn't destroy the shortlists and templates inside it.
    /// </summary>
    public static UserSettings Load(string folder)
    {
        string file = Path.Combine(folder, "settings.json");
        try
        {
            if (File.Exists(file))
                return (JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(file))
                    ?? throw new JsonException("The settings file must contain an object.")).Sanitized();

            // The first version only stored the currency, in its own file.
            string old = Path.Combine(folder, "currency.txt");
            return new UserSettings { Currency = File.Exists(old) ? File.ReadAllText(old).Trim() : null };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            try { File.Copy(file, file + ".bad", overwrite: true); } catch (Exception) { /* nothing more to do */ }
            return new UserSettings();
        }
    }

    /// <summary>Repairs what a hand-edited or older file can get wrong (nulls, a zero zoom, nonsense window sizes).</summary>
    public UserSettings Sanitized()
    {
        MyClub ??= "";
        Mode ??= "Players";
        Theme ??= "Backroom Dark";
        PlayerShortlist ??= [];
        StaffShortlist ??= [];
        Filters ??= [];
        Sorting ??= [];
        HiddenColumns ??= [];
        if (!Enum.IsDefined(EditorPage)) EditorPage = EditorPage.Attributes;
        AttributeFilters ??= [];
        Presets = (Presets ?? []).ToDictionary(
            entry => entry.Key,
            entry =>
            {
                var preset = entry.Value;
                if (preset is null) return new FilterPreset([], []);
                return preset with
                {
                    Filters = (preset.Filters ?? []).ToDictionary(filter => filter.Key, filter => filter.Value ?? ""),
                    AttributeFilters = (preset.AttributeFilters ?? []).Where(filter => !string.IsNullOrWhiteSpace(filter)).ToList(),
                    Sort = preset.Sort is { Column: { Length: > 0 } } ? preset.Sort : null
                };
            });
        Templates ??= [];
        Freezes = (Freezes ?? []).Where(f => f is { Owner.Length: > 0, Key.Length: > 0, Value.Length: > 0 and <= 16 }).ToList();
        Zoom = double.IsFinite(Zoom) && Zoom is >= 0.7 and <= 1.8 ? Zoom : 1;
        if (!double.IsFinite(WindowWidth) || !double.IsFinite(WindowHeight)) WindowWidth = WindowHeight = 0;
        if (!double.IsFinite(ListWidth)) ListWidth = 0;
        if (WindowLeft is { } l && !double.IsFinite(l) || WindowTop is { } t && !double.IsFinite(t)) WindowLeft = WindowTop = null;
        return this;
    }

    /// <summary>Writes to a temporary file and swaps it in, so a crash mid-save can't leave a half-written settings file.</summary>
    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "settings.json");
        string temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, file, overwrite: true);
    }
}

public sealed record SortChoice(string Column, bool Descending);
public sealed record FilterPreset(
    Dictionary<string, string> Filters,
    List<string> AttributeFilters,
    string? Mode = null,
    SortChoice? Sort = null);
