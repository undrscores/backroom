using FmEditor.Game;

namespace FmEditor.App.ViewModels;

/// <summary>Player templates: a player's attributes, positions and personality saved under a name.</summary>
public sealed partial class MainViewModel
{
    public IReadOnlyList<string> TemplateNames => Settings.Templates.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Saves the selected player's attributes, positions and personality as a template named after them.</summary>
    public void SaveTemplate(string? name = null)
    {
        if (SelectedPlayer is not { } row) return;
        try
        {
            string title = string.IsNullOrWhiteSpace(name) ? row.Name : name.Trim();
            Settings.Templates[title] = PlayerTemplate.From(PlayerClipboard.Copy(row.Summary.Player));
            SaveSettings();
            Status = $"Saved a template named \"{title}\".";
        }
        catch (Exception ex)
        {
            Status = $"Could not save a template from {row.Name}: {ex.Message}";
        }
    }

    public void ApplyTemplate(string name, CopyParts parts)
    {
        if (!Settings.Templates.TryGetValue(name, out var template)) return;
        _clipboard = template.ToClipboard(name);
        PasteOntoSelection(parts);
    }

    public void DeleteTemplate(string name)
    {
        if (!Settings.Templates.Remove(name)) return;
        SaveSettings();
        Status = $"Deleted the template \"{name}\".";
    }
}
