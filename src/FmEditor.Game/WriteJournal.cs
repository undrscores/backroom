using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>
/// Remembers what each edit replaced, so the last one can be undone. Writes close together (a slider drag, a quick
/// action, a mass edit) count as one step. Reads and writes pass straight through to the game.
/// </summary>
public sealed class WriteJournal : IMemory
{
    private const int GapMilliseconds = 700;
    private const int MaxSteps = 100;

    private sealed record Entry(ObjectGuard Guard, nint Address, byte[] Old, byte[] New);

    private readonly IMemory _memory;
    private readonly Func<long> _clock;
    private readonly List<List<Entry>> _steps = [];
    private readonly List<List<Entry>> _redo = [];
    private long _lastWrite;
    private bool _undoing;
    private bool _explicitStep;

    public WriteJournal(IMemory memory, Func<long>? clock = null)
    {
        _memory = memory;
        _clock = clock ?? (() => Environment.TickCount64);
    }

    public bool TryReadBytes(nint address, Span<byte> buffer) => _memory.TryReadBytes(address, buffer);

    public bool TryWriteBytes(nint address, ReadOnlySpan<byte> data) => _memory.TryWriteBytes(address, data);

    /// <summary>Raised for every write made through the editor (including undo and redo), before it is applied.</summary>
    public event Action<nint, byte[]>? Written;

    public bool CanRedo { get { lock (_steps) return _redo.Count > 0; } }

    /// <summary>Keeps all writes in a long-running operation together as one undoable step.</summary>
    public IDisposable BeginStep()
    {
        Monitor.Enter(_steps);
        if (_explicitStep)
        {
            Monitor.Exit(_steps);
            throw new InvalidOperationException("An explicit journal step is already active.");
        }

        _explicitStep = true;
        _steps.Add([]);
        if (_steps.Count > MaxSteps) _steps.RemoveAt(0);
        return new StepScope(this);
    }

    /// <summary>Called by <see cref="ObjectGuard"/> just before it writes.</summary>
    internal void Record(ObjectGuard guard, nint address, ReadOnlySpan<byte> data)
    {
        lock (_steps)
        {
            Written?.Invoke(address, data.ToArray()); // even undo and redo: a frozen value follows what the user put back
            if (_undoing) return;
            var old = new byte[data.Length];
            if (!_memory.TryReadBytes(address, old) || data.SequenceEqual(old)) return;

            long now = _clock();
            if (_steps.Count == 0 || (!_explicitStep && now - _lastWrite > GapMilliseconds)) _steps.Add([]);
            if (_steps.Count > MaxSteps) _steps.RemoveAt(0);
            _lastWrite = now;
            _redo.Clear();
            _steps[^1].Add(new Entry(guard, address, old, data.ToArray()));
        }
    }

    private void EndStep()
    {
        try
        {
            if (_steps.Count > 0 && _steps[^1].Count == 0) _steps.RemoveAt(_steps.Count - 1);
            _explicitStep = false;
            _lastWrite = long.MinValue / 2;
        }
        finally
        {
            Monitor.Exit(_steps);
        }
    }

    private sealed class StepScope(WriteJournal journal) : IDisposable
    {
        private WriteJournal? _journal = journal;

        public void Dispose() => Interlocked.Exchange(ref _journal, null)?.EndStep();
    }

    /// <summary>
    /// Puts back everything the last step replaced. Returns how many values were restored and how many could not be
    /// (their object is gone); (0, 0) means there was nothing to undo. The step can be brought back with <see cref="Redo"/>.
    /// </summary>
    public (int Restored, int Failed) Undo()
    {
        lock (_steps)
        {
            if (_steps.Count == 0) return (0, 0);
            var step = _steps[^1];
            _steps.RemoveAt(_steps.Count - 1);
            _redo.Add(step);
            return Replay(step, forward: false);
        }
    }

    /// <summary>Repeats the step that was last undone. (0, 0) means there was nothing to redo.</summary>
    public (int Restored, int Failed) Redo()
    {
        lock (_steps)
        {
            if (_redo.Count == 0) return (0, 0);
            var step = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            _steps.Add(step);
            _lastWrite = long.MinValue / 2; // the next edit starts its own step
            return Replay(step, forward: true);
        }
    }

    private (int Restored, int Failed) Replay(List<Entry> step, bool forward)
    {
        int restored = 0, failed = 0;
        _undoing = true;
        try
        {
            for (int n = 0; n < step.Count; n++)
            {
                var entry = step[forward ? n : step.Count - 1 - n];
                try
                {
                    if (entry.Guard.TryWriteBytes(entry.Address, forward ? entry.New : entry.Old)) restored++;
                    else failed++;
                }
                catch (StaleObjectException) { failed++; }
            }
        }
        finally
        {
            _undoing = false;
        }
        return (restored, failed);
    }
}
