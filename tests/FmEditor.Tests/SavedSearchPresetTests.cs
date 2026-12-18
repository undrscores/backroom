using FmEditor.App.ViewModels;
using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class SavedSearchPresetTests
{
    [Theory]
    [InlineData(ViewMode.Players, "CA", ViewMode.Staff, "Name")]
    [InlineData(ViewMode.Staff, "Name", ViewMode.Clubs, "Balance")]
    [InlineData(ViewMode.Clubs, "Balance", ViewMode.Players, "PA")]
    public void Presets_save_apply_and_delete_filters_and_sort_for_their_list(
        ViewMode mode, string sortColumn, ViewMode otherMode, string otherSortColumn)
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var viewModel = new MainViewModel(folder)
            {
                Mode = mode,
                SearchText = "scouting",
                MinAge = "21",
                PresetName = "Scouting list",
            };
            if (mode == ViewMode.Players) viewModel.MinCa = "140";
            if (mode == ViewMode.Staff) viewModel.Gender = MainViewModel.WomenOnly;
            viewModel.SetSort(mode.ToString(), sortColumn, descending: true);
            viewModel.SavePresetCommand.Execute(null);

            var saved = Assert.Single(viewModel.Settings.Presets);
            Assert.Equal(mode.ToString(), saved.Value.Mode);
            Assert.Equal(new SortChoice(sortColumn, true), saved.Value.Sort);
            var persisted = Assert.Single(UserSettings.Load(folder).Presets);
            Assert.Equal(mode.ToString(), persisted.Value.Mode);
            Assert.Equal(new SortChoice(sortColumn, true), persisted.Value.Sort);

            viewModel.SelectedPreset = null;
            viewModel.Mode = otherMode;
            viewModel.SearchText = "changed";
            viewModel.SetSort(otherMode.ToString(), otherSortColumn, descending: false);
            var otherSort = viewModel.Settings.Sorting[otherMode.ToString()];
            viewModel.Settings.Sorting[mode.ToString()] = new SortChoice(sortColumn, false);
            viewModel.SelectedPreset = "Scouting list";

            Assert.Equal(mode, viewModel.Mode);
            Assert.Equal("scouting", viewModel.SearchText);
            Assert.Equal("21", viewModel.MinAge);
            if (mode == ViewMode.Players) Assert.Equal("140", viewModel.MinCa);
            if (mode == ViewMode.Staff) Assert.Equal(MainViewModel.WomenOnly, viewModel.Gender);
            Assert.Equal(new SortChoice(sortColumn, true), viewModel.Settings.Sorting[mode.ToString()]);
            Assert.Equal(otherSort, viewModel.Settings.Sorting[otherMode.ToString()]);

            viewModel.DeletePresetCommand.Execute(null);
            Assert.Empty(viewModel.Settings.Presets);
            Assert.Empty(UserSettings.Load(folder).Presets);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Legacy_presets_keep_the_current_list_and_sort()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "settings.json"),
                """{"Presets":{"Legacy":{"Filters":{"search":"keeper"},"AttributeFilters":[]}}}""");
            using var viewModel = new MainViewModel(folder) { Mode = ViewMode.Clubs };
            var sort = new SortChoice("Balance", true);
            viewModel.Settings.Sorting["Clubs"] = sort;

            viewModel.SelectedPreset = "Legacy";

            Assert.Equal(ViewMode.Clubs, viewModel.Mode);
            Assert.Equal("keeper", viewModel.SearchText);
            Assert.Equal(sort, viewModel.Settings.Sorting["Clubs"]);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
