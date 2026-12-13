using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>
/// Values the user has locked. <see cref="Enforce"/> puts a locked value back whenever the game has changed it
/// (training, ageing, a match). An edit made through the editor is not fought: <see cref="NoteWrite"/> (called by the
/// <see cref="WriteJournal"/>) makes the new value the one to keep.
/// </summary>
public sealed class FreezeList
{
    private sealed class Entry(nint address, byte[] value, string label, Func<bool> isCurrent)
    {
        public nint Address { get; } = address;
        public byte[] Value { get; } = value;
        public string Label { get; } = label;
        public Func<bool> IsCurrent { get; } = isCurrent;
    }

    private readonly Dictionary<nint, Entry> _entries = [];

    public int Count { get { lock (_entries) return _entries.Count; } }

    public bool IsFrozen(nint address) { lock (_entries) return _entries.ContainsKey(address); }

    /// <summary>Locks the <paramref name="width"/> bytes at <paramref name="address"/> at whatever they hold now.</summary>
    /// <param name="isCurrent">False once the object at the address has been replaced (another save loaded); the lock is then dropped.</param>
    public void Freeze(IMemory memory, nint address, int width, string label, Func<bool> isCurrent)
    {
        var value = memory.ReadBytes(address, width);
        lock (_entries) _entries[address] = new Entry(address, value, label, isCurrent);
    }

    public bool Unfreeze(nint address) { lock (_entries) return _entries.Remove(address); }

    public void Clear() { lock (_entries) _entries.Clear(); }

    /// <summary>Called for every edit made through the editor: a locked value that was edited keeps the new value.</summary>
    public void NoteWrite(nint address, byte[] data)
    {
        lock (_entries)
        {
            foreach (var entry in _entries.Values)
            {
                nint from = Math.Max(address, entry.Address);
                nint to = Math.Min(address + data.Length, entry.Address + entry.Value.Length);
                for (nint a = from; a < to; a++)
                    entry.Value[a - entry.Address] = data[(int)(a - address)];
            }
        }
    }

    /// <summary>
    /// Puts back every locked value the game has changed. Locks on objects that are gone are dropped.
    /// Returns how many values were put back.
    /// </summary>
    public int Enforce(IMemory memory)
    {
        List<Entry> snapshot;
        lock (_entries) snapshot = [.. _entries.Values];

        int repaired = 0;
        Span<byte> current = stackalloc byte[16];
        foreach (var entry in snapshot)
        {
            bool alive;
            try { alive = entry.IsCurrent(); }
            catch (Exception) { alive = false; }
            if (!alive) { Unfreeze(entry.Address); continue; }

            var now = current[..Math.Min(entry.Value.Length, current.Length)];
            if (!memory.TryReadBytes(entry.Address, now)) continue;
            byte[] wanted;
            lock (_entries) wanted = [.. entry.Value];
            if (now.SequenceEqual(wanted)) continue;
            if (memory.TryWriteBytes(entry.Address, wanted)) repaired++;
        }
        return repaired;
    }
}
