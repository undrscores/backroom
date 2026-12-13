using FmEditor.Game;
using FmEditor.Memory;

namespace FmEditor.App.ViewModels;

/// <summary>What an editor needs to lock values: the session's lock list, raw memory to read them from, and a check that the object is still the same one.</summary>
public sealed record FreezeSupport(FreezeList List, IMemory Memory, Func<bool> IsCurrent);
