using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>Named filter combinations ("U21 wonderkid CBs") that can be saved and recalled.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<string> PresetNames { get; } = [];

    [ObservableProperty] private string _presetName = "";
    [ObservableProperty] private string? _selectedPreset;

    /// <summary>Above zero while a preset is being applied, so the lists are filtered once at the end.</summary>
    private int _holdFilter;

    private void LoadPresetNames()
    {
        foreach (var name in Settings.Presets.Keys.Order(StringComparer.CurrentCultureIgnoreCase)) PresetNames.Add(name);
    }

    private Dictionary<string, string> CaptureFilters() => new()
    {
        ["search"] = SearchText, ["position"] = Position ?? AnyPosition, ["gender"] = Gender ?? AnyGender, ["minAge"] = MinAge, ["maxAge"] = MaxAge,
        ["minCa"] = MinCa, ["minPa"] = MinPa, ["expiresBy"] = ExpiresBy, ["role"] = SelectedRole ?? BestRoleOption,
        ["minRole"] = MinRole, ["requireFit"] = RequireFit ? "true" : "false",
        ["onlyMyClub"] = OnlyMyClub ? "true" : "false", ["shortlistOnly"] = ShortlistOnly ? "true" : "false",
    };

    [RelayCommand]
#pragma warning disable MVVMTK0034 // the setter would re-apply the preset
    private void SavePreset()
    {
        string name = PresetName.Trim();
        if (name.Length == 0)
        {
            Status = "Type a name for the preset first.";
            return;
        }
        bool existed = Settings.Presets.ContainsKey(name);
        Settings.Presets[name] = new FilterPreset(
            CaptureFilters(),
            ActiveAttributeFilters().Select(f => f.ToString()).ToList(),
            Mode.ToString(),
            Settings.Sorting.GetValueOrDefault(Mode.ToString()));
        if (!existed) PresetNames.Add(name);
        _selectedPreset = name;
        OnPropertyChanged(nameof(SelectedPreset));
        Status = existed ? $"Updated preset \"{name}\"." : $"Saved preset \"{name}\".";
        SaveSettings();
    }

    [RelayCommand]
    private void DeletePreset()
    {
        string name = PresetName.Trim();
        if (!Settings.Presets.Remove(name))
        {
            Status = "Pick a saved preset to delete.";
            return;
        }
        PresetNames.Remove(name);
        _selectedPreset = null;
        OnPropertyChanged(nameof(SelectedPreset));
        PresetName = "";
        Status = $"Deleted preset \"{name}\".";
        SaveSettings();
    }

#pragma warning restore MVVMTK0034

    partial void OnSelectedPresetChanged(string? value)
    {
        if (value is null || !Settings.Presets.TryGetValue(value, out var preset)) return;
        PresetName = value;
        ViewMode? presetMode = preset.Mode is { } modeName
            && Enum.TryParse(modeName, ignoreCase: true, out ViewMode parsed)
            && Enum.IsDefined(parsed)
                ? parsed
                : null;
        _holdFilter++;
        try
        {
            if (presetMode is { } mode) Mode = mode;
            string Get(string key, string fallback = "") => preset.Filters.GetValueOrDefault(key, fallback);
            SearchText = Get("search");
            Position = Get("position", AnyPosition);
            Gender = GenderOptions.Contains(Get("gender")) ? Get("gender") : AnyGender;
            MinAge = Get("minAge");
            MaxAge = Get("maxAge");
            MinCa = Get("minCa");
            MinPa = Get("minPa");
            ExpiresBy = Get("expiresBy");
            SelectedRole = RoleOptions.Contains(Get("role")) ? Get("role") : BestRoleOption;
            MinRole = Get("minRole");
            RequireFit = Get("requireFit", "true") == "true";
            OnlyMyClub = Get("onlyMyClub") == "true";
            ShortlistOnly = Get("shortlistOnly") == "true";

            AttributeFilterRows.Clear();
            foreach (var filter in preset.AttributeFilters.Select(AttributeFilter.Parse).OfType<AttributeFilter>())
                AttributeFilterRows.Add(new(NameFormat.Humanize(filter.Attribute), filter.Minimum.ToString(), AttributeFiltersChanged));
            ShowAttributeFilters = AttributeFilterRows.Count > 0;
            AttributeFiltersChanged();

            if (presetMode is { } sortedMode)
            {
                string list = sortedMode.ToString();
                Settings.Sorting.Remove(list);
                if (preset.Sort is { } sort && HasSortColumn(sortedMode, sort.Column))
                    Settings.Sorting[list] = sort;
            }
        }
        finally
        {
            _holdFilter--;
        }
        ApplyFilter();
        SaveSettings();
        Status = $"Applied preset \"{value}\".";
    }
}
