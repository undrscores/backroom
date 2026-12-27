using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class SettingsHardeningTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fmeditor-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_damaged_file_is_kept_as_bad_and_defaults_are_used()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{ not json");

        var loaded = UserSettings.Load(_folder);

        Assert.Equal("", loaded.MyClub);
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_folder, "settings.json.bad")));
    }

    [Fact]
    public void A_null_root_settings_file_is_kept_as_bad()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "null");

        var loaded = UserSettings.Load(_folder);

        Assert.Equal("", loaded.MyClub);
        Assert.Equal("null", File.ReadAllText(Path.Combine(_folder, "settings.json.bad")));
    }

    [Fact]
    public void Nulls_and_a_zero_zoom_in_the_file_are_repaired()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"),
            """{ "Zoom": 0, "PlayerShortlist": null, "Templates": null, "MyClub": null }""");

        var loaded = UserSettings.Load(_folder);

        Assert.Equal(1, loaded.Zoom);
        Assert.Empty(loaded.PlayerShortlist);
        Assert.Empty(loaded.Templates);
        Assert.Equal("", loaded.MyClub);
    }

    [Theory]
    [InlineData("{\"EditorPage\":2,\"CollapsedPanels\":[\"contract\"]}", EditorPage.Contract)]
    [InlineData("{\"EditorPage\":99}", EditorPage.Attributes)]
    [InlineData("{}", EditorPage.Attributes)]
    public void The_editor_page_is_remembered_and_an_unknown_one_falls_back(string json, EditorPage expected)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), json);

        Assert.Equal(expected, UserSettings.Load(_folder).EditorPage);
    }

    [Fact]
    public void Saving_leaves_no_temporary_file_behind()
    {
        new UserSettings().Save(_folder);
        new UserSettings { MyClub = "Hammarby" }.Save(_folder);

        Assert.False(File.Exists(Path.Combine(_folder, "settings.json.tmp")));
        Assert.Equal("Hammarby", UserSettings.Load(_folder).MyClub);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData(null, "")]
    public void Csv_cells_are_escaped(string? input, string expected) =>
        Assert.Equal(expected, CsvText.Escape(input));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("  =1+1", "'  =1+1")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("=1,2", "\"'=1,2\"")]
    public void Csv_formula_cells_are_kept_as_text(string input, string expected) =>
        Assert.Equal(expected, CsvText.Escape(input));

    [Fact]
    public void Window_position_survives_a_save_and_nonsense_is_dropped()
    {
        new UserSettings { WindowLeft = 120.5, WindowTop = 40 }.Save(_folder);
        var loaded = UserSettings.Load(_folder);
        Assert.Equal(120.5, loaded.WindowLeft);
        Assert.Equal(40, loaded.WindowTop);

        Assert.Null(new UserSettings { WindowLeft = double.PositiveInfinity, WindowTop = 5 }.Sanitized().WindowLeft);
        Assert.Null(new UserSettings().WindowLeft);
    }

    [Fact]
    public void A_settings_file_without_a_theme_gets_the_default_one()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<UserSettings>("""{"Theme":null}""")!.Sanitized();
        Assert.Equal("Backroom Dark", settings.Theme);
    }

    [Fact]
    public void Incomplete_saved_presets_are_repaired_when_loaded()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(
            """{"Presets":{"Null":null,"Partial":{"Filters":{"SearchText":null},"AttributeFilters":null,"Sort":{"Column":null,"Descending":true}}}}""")!.Sanitized();

        Assert.Empty(settings.Presets["Null"].Filters);
        Assert.Equal("", settings.Presets["Partial"].Filters["SearchText"]);
        Assert.Empty(settings.Presets["Partial"].AttributeFilters);
        Assert.Null(settings.Presets["Partial"].Sort);
    }
}
