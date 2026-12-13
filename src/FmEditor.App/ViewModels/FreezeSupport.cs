using FmEditor.Game;
using FmEditor.Memory;

namespace FmEditor.App.ViewModels;

/// <summary>
/// What an editor needs to lock values: the session's lock list, raw memory to read them from, a check that the object
/// is still the same one, and who the person is (so the locks can be remembered between sessions).
/// </summary>
public sealed record FreezeSupport(FreezeList List, IMemory Memory, Func<bool> IsCurrent, string Owner);

/// <summary>Names every lockable field of an editor ("Mental/Determination", "#/Current ability") so a saved lock can find it again.</summary>
public static class FreezeKeys
{
    public static void Assign(IEnumerable<FieldCategoryViewModel> categories, IEnumerable<NumberFieldViewModel> numbers)
    {
        foreach (var c in categories)
            foreach (var f in c.Fields) f.FreezeKey = $"{c.Title}/{f.Name}";
        foreach (var n in numbers) n.FreezeKey = $"#/{n.DisplayName}";
    }

    /// <summary>Locks the field called <paramref name="key"/> at <paramref name="value"/>; false when this editor has no such field.</summary>
    public static bool Restore(IEnumerable<FieldCategoryViewModel> categories, IEnumerable<NumberFieldViewModel> numbers, string key, byte[] value) =>
        categories.SelectMany(c => c.Fields).FirstOrDefault(f => f.FreezeKey == key)?.RestoreFrozen(value)
        ?? numbers.FirstOrDefault(n => n.FreezeKey == key)?.RestoreFrozen(value)
        ?? false;
}
