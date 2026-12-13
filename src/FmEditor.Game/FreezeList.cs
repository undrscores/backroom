using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>A lock that is kept between sessions: whose value, which field (by name) and the value to keep.</summary>
public sealed record SavedFreeze(string Owner, string Key, byte[] Value);

/// <summary>
/// Values the user has locked. <see cref="Enforce"/> puts a locked value back whenever the game has changed it
/// (training, ageing, a match). An edit made through the editor is not fought: <see cref="NoteWrite"/> (called by the
/// <see cref="WriteJournal"/>) makes the new value the one to keep.
/// </summary>
public sealed class FreezeList
{
    private sealed class Entry(nint address, byte[] value, string label, string? owner, Func<bool> isCurrent)
    {
        public nint Address { get; } = address;
        public byte[] Value { get; } = value;
        /// <summary>Names the field within its owner, so the lock can be found again after a restart.</summary>
        public string Label { get; } = label;
        public string? Owner { get; } = owner;
        public Func<bool> IsCurrent { get; } = isCurrent;
    }

    private readonly Dictionary<nint, Entry> _entries = [];
    private readonly List<SavedFreeze> _lost = [];
    private int _version;

    public int Count { get { lock (_entries) return _entries.Count; } }

    /// <summary>Goes up whenever a lock is added, removed or given a new value; lets the caller save only when something changed.</summary>
    public int Version { get { lock (_entries) return _version; } }

    public bool IsFrozen(nint address) { lock (_entries) return _entries.ContainsKey(address); }

    /// <summary>Locks the <paramref name="width"/> bytes at <paramref name="address"/> at whatever they hold now.</summary>
    /// <param name="label">Names the field within <paramref name="owner"/>.</param>
    /// <param name="isCurrent">False once the object at the address has been replaced (another save loaded); the lock is then dropped.</param>
    /// <param name="owner">Identifies the person; locks with an owner can be saved and restored.</param>
    public void Freeze(IMemory memory, nint address, int width, string label, Func<bool> isCurrent, string? owner = null) =>
        Restore(memory, address, memory.ReadBytes(address, width), label, isCurrent, owner);

    /// <summary>Locks the bytes at <paramref name="address"/> at <paramref name="value"/>; the next <see cref="Enforce"/> writes it if the game holds something else.</summary>
    public void Restore(IMemory memory, nint address, byte[] value, string label, Func<bool> isCurrent, string? owner = null)
    {
        lock (_entries)
        {
            _entries[address] = new Entry(address, [.. value], label, owner, isCurrent);
            _version++;
        }
    }

    public bool Unfreeze(nint address)
    {
        lock (_entries)
        {
            bool removed = _entries.Remove(address);
            if (removed) _version++;
            return removed;
        }
    }

    /// <summary>Releases the lock on the field <paramref name="label"/> of <paramref name="owner"/>.</summary>
    public bool Unfreeze(string owner, string label)
    {
        lock (_entries)
        {
            var hit = _entries.Values.FirstOrDefault(e => e.Owner == owner && e.Label == label);
            return hit is not null && Unfreeze(hit.Address);
        }
    }

    public void Clear()
    {
        lock (_entries)
        {
            _entries.Clear();
            _lost.Clear();
            _version++;
        }
    }

    /// <summary>The locks that belong to a person, in a form that can be stored and restored later.</summary>
    public IReadOnlyList<SavedFreeze> Saved()
    {
        lock (_entries)
            return _entries.Values.Where(e => e.Owner is not null).Select(e => new SavedFreeze(e.Owner!, e.Label, [.. e.Value])).ToList();
    }

    /// <summary>Locks that were dropped because their object was replaced. They are handed over once, so they can be kept for later.</summary>
    public IReadOnlyList<SavedFreeze> TakeLost()
    {
        lock (_entries)
        {
            var result = _lost.ToList();
            _lost.Clear();
            return result;
        }
    }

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
                {
                    byte b = data[(int)(a - address)];
                    if (entry.Value[a - entry.Address] == b) continue;
                    entry.Value[a - entry.Address] = b;
                    _version++;
                }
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
            if (!alive)
            {
                lock (_entries)
                    if (Unfreeze(entry.Address) && entry.Owner is not null)
                        _lost.Add(new SavedFreeze(entry.Owner, entry.Label, [.. entry.Value]));
                continue;
            }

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
