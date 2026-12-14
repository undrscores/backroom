using System.Runtime.InteropServices;
using FmEditor.Memory;

namespace FmEditor.Game;

/// <summary>An attached, running FM27: process handle + layout + the vtables used to find objects.</summary>
public sealed class GameSession : IDisposable
{
    private readonly Dictionary<string, nint> _vtables;

    public ProcessHandle Process { get; }

    /// <summary>What players, staff and clubs write through, so edits can be undone.</summary>
    public WriteJournal Journal { get; }

    /// <summary>Values the user has locked; <see cref="FreezeList.Enforce"/> keeps them in place.</summary>
    public FreezeList Freezes { get; }
    public GameLayout Layout { get; }
    public ModuleInfo Module { get; }

    /// <summary>The running game's version, e.g. "0.9.2667.0"; null when it can't be told (not a Store package).</summary>
    public string? GameBuild => BuildFromPackage(Process.PackageFullName);

    /// <summary>True when the game is known to be a different version from the one the layout was made for.</summary>
    public bool IsBuildMismatch => GameBuild is { } build && build != Layout.Build && !Layout.AlsoVerified.Contains(build);

    /// <summary>"Name_0.9.2667.0_x64__publisher" → "0.9.2667.0".</summary>
    public static string? BuildFromPackage(string? packageFullName) =>
        packageFullName?.Split('_') is [_, var version, ..] ? version : null;

    public nint PlayerVtable => _vtables[Layout.Player.ClassName!];
    public nint PlayingDataVtable => _vtables[Layout.PlayingData.ClassName!];

    private GameSession(ProcessHandle process, GameLayout layout, ModuleInfo module, Dictionary<string, nint> vtables)
    {
        Process = process;
        Journal = new WriteJournal(process);
        Freezes = new FreezeList();
        Journal.Written += Freezes.NoteWrite;
        Journal.SameSave = () => IsSameSave;
        Layout = layout;
        Module = module;
        _vtables = vtables;
    }

    /// <summary>
    /// Opens FM27 and locates the classes we need (plus any <paramref name="extraClasses"/>).
    /// Throws with a readable message on failure.
    /// </summary>
    public static GameSession Attach(GameLayout layout, string? processHint = null, bool write = true, params string[] extraClasses)
    {
        var process = GameLocator.Find(processHint)
            ?? throw new InvalidOperationException("FM27 is not running.");

        var handle = ProcessHandle.Open(process.Id, write);
        try
        {
            var module = handle.FindModule(layout.Module)
                ?? throw new InvalidOperationException($"{layout.Module} is not loaded yet. Load a save first.");

            var rtti = RttiLocator.Load(handle, module);
            var vtables = new Dictionary<string, nint>();
            string[] required = [layout.Player.ClassName!, layout.PlayingData.ClassName!];
            foreach (var cls in required.Concat(extraClasses).Concat(layout.OptionalClasses).Distinct())
            {
                if (rtti.FindVtable(cls) is { } vt) vtables[cls] = vt;
                else if (required.Contains(cls))
                    throw new InvalidOperationException($"Could not find {cls}. Unsupported game version?");
            }

            return new GameSession(handle, layout, module, vtables);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public bool HasClass(string className) => _vtables.ContainsKey(className);

    public nint? VtableOf(string className) => _vtables.TryGetValue(className, out var v) ? v : null;

    /// <summary>One kind of object to look for in a heap scan, optionally verified by a second vtable at a fixed offset.</summary>
    public readonly record struct ScanTarget(nint Vtable, int CheckOffset = -1, nint CheckVtable = 0);

    /// <summary>
    /// Finds every live object of a class by scanning the heap for its primary vtable. Optionally checks that
    /// an embedded sub-object's vtable sits at <paramref name="checkOffset"/> (filters stale copies).
    /// </summary>
    public IReadOnlyList<nint> FindObjects(nint vtable, int checkOffset = -1, nint checkVtable = 0) =>
        FindObjects([new ScanTarget(vtable, checkOffset, checkVtable)])[0];

    /// <summary>Finds several kinds of object in one pass over the heap (a pass is the slow part). Results are in target order, each sorted.</summary>
    public IReadOnlyList<nint>[] FindObjects(IReadOnlyList<ScanTarget> targets)
    {
        var regions = Process.GetWritableRegions().Where(r => r.Type == RegionType.Private).ToList();
        var found = targets.Select(_ => new List<nint>()).ToArray();
        if (targets.Count == 0) return [];
        var vtables = targets.Select(t => (long)t.Vtable).ToArray();
        long low = vtables.Min(), high = vtables.Max();
        const int chunk = 4 * 1024 * 1024;

        Parallel.ForEach(regions, () => new byte[chunk], (region, _, buffer) =>
        {
            for (long offset = 0; offset < region.Size; offset += chunk)
            {
                int length = (int)Math.Min(chunk, region.Size - offset);
                var span = buffer.AsSpan(0, length);
                if (!Process.TryReadBytes(region.BaseAddress + (nint)offset, span)) continue;

                var qwords = MemoryMarshal.Cast<byte, long>(span[..(length & ~7)]);
                for (int i = 0; i < qwords.Length; i++)
                {
                    long q = qwords[i];
                    if (q < low || q > high) continue; // vtables sit close together, so most words fail this cheap test
                    for (int t = 0; t < vtables.Length; t++)
                    {
                        if (q != vtables[t]) continue;
                        nint address = region.BaseAddress + (nint)offset + i * 8;
                        int checkOffset = targets[t].CheckOffset;
                        if (checkOffset >= 0)
                        {
                            int j = i + checkOffset / 8;
                            long sub = j < qwords.Length ? qwords[j] : Process.Read<long>(address + checkOffset);
                            if (sub != targets[t].CheckVtable) continue;
                        }
                        lock (found[t]) found[t].Add(address);
                    }
                }
            }
            return buffer;
        }, _ => { });

        foreach (var list in found) list.Sort();
        return found;
    }

    /// <summary>Everything the editor lists, found in a single pass over the heap.</summary>
    public sealed record HeapScan(IReadOnlyList<Player> Players, IReadOnlyList<Staff> Staff, IReadOnlyList<nint> Clubs, IReadOnlyList<CurrencyInfo> Currencies);

    public HeapScan ScanAll()
    {
        var targets = new List<ScanTarget> { new(PlayerVtable, Layout.Player["playingData"], PlayingDataVtable) };
        int? staffAt = Layout.NonPlayingData.ClassName is { } npd && VtableOf(npd) is { } sv ? Add(new(sv)) : null;
        int? clubAt = Layout.Club.ClassName is { } cc && VtableOf(cc) is { } cv ? Add(new(cv)) : null;
        int? currencyAt = Layout.Currency.ClassName is { } cur && VtableOf(cur) is { } uv ? Add(new(uv)) : null;
        int? gameUiAt = Layout.GameUi?.ClassName is { } gu && VtableOf(gu) is { } gv ? Add(new(gv)) : null;
        int Add(ScanTarget t) { targets.Add(t); return targets.Count - 1; }

        // Counted before the lists are read (when the counter is already known), so a save loaded while they are
        // being read counts as a change.
        nint previous = _gameUi;
        long? before = previous == 0 ? null : ReadLoads(previous);
        var found = FindObjects(targets);
        if (gameUiAt is null) ForgetSaveCounter();
        else WatchSaveCounter(found[gameUiAt.Value], previous, before);

        var nonPlaying = staffAt is null ? [] : found[staffAt.Value];
        return new HeapScan(
            PlayersFrom(found[0], nonPlaying),
            StaffFrom(nonPlaying),
            clubAt is null ? [] : found[clubAt.Value],
            currencyAt is null ? [] : ReadCurrencies(found[currencyAt.Value]));
    }

    private IReadOnlyList<CurrencyInfo> ReadCurrencies(IEnumerable<nint> addresses) =>
        addresses.Select(a => CurrencyInfo.FromRecord(Process, Layout, a))
            .Where(c => c.Name.Length > 0).DistinctBy(c => c.Name).OrderBy(c => c.Name).ToList();

    /// <summary>Lists every player in the loaded save, player-coaches included.</summary>
    public IReadOnlyList<Player> FindPlayers()
    {
        var targets = new List<ScanTarget> { new(PlayerVtable, Layout.Player["playingData"], PlayingDataVtable) };
        if (Layout.NonPlayingData.ClassName is { } cls && VtableOf(cls) is { } vt) targets.Add(new(vt));
        var found = FindObjects(targets);
        return PlayersFrom(found[0], found.Length > 1 ? found[1] : []);
    }

    /// <summary>
    /// Lists staff / non-players: every db::NON_PLAYING_DATA sits at a fixed offset inside its owner,
    /// so the owner starts that many bytes earlier. Unnamed placeholder records are skipped.
    /// </summary>
    public IReadOnlyList<Staff> FindStaff()
    {
        if (Layout.NonPlayingData.ClassName is not { } cls || VtableOf(cls) is not { } vt) return [];
        return StaffFrom(FindObjects(vt));
    }

    /// <summary>
    /// The players found by their class, plus the player-coaches. Those have a class of their own, so the scan for
    /// db::ACTUAL_PLAYER misses them; but they carry a db::NON_PLAYING_DATA (their coaching side) right where a
    /// plain player's person block starts, which pushes their person block along. So a NON_PLAYING_DATA with a
    /// player's PLAYING_DATA at the right distance before it marks a player-coach.
    /// </summary>
    private List<Player> PlayersFrom(IReadOnlyList<nint> players, IReadOnlyList<nint> nonPlaying)
    {
        var result = players.AsParallel().AsOrdered().Select(a => new Player(Journal, Layout, a)).ToList();
        if (Layout.Player.PersonBlock is not { } personBlock || Layout.Player.MaxShift == 0) return result;

        var known = players.ToHashSet();
        int playingData = Layout.Player["playingData"];
        var coaches = nonPlaying.AsParallel().AsOrdered()
            .Select(npd => npd - personBlock)
            .Where(start => !known.Contains(start)
                && FmText.Pointer(Process, start + playingData) is var pd && pd != 0
                && FmText.Pointer(Process, pd) == PlayingDataVtable)
            .Select(start => new Player(Journal, Layout, start))
            .Where(p => p.Shift != 0 && p.LastName.Length > 0) // only keep what reads as a shifted player
            .ToList();
        result.AddRange(coaches);
        return result;
    }

    /// <summary>
    /// The staff that own these NON_PLAYING_DATA blocks. Each one's person block is found by its names (the human
    /// manager's sits further on). His class also holds an account placeholder with a name but no birth date, nation or
    /// contract; it is skipped.
    /// </summary>
    private List<Staff> StaffFrom(IReadOnlyList<nint> nonPlaying)
    {
        int embed = Layout.Staff["nonPlayingData"];
        return nonPlaying.AsParallel().AsOrdered()
            .Select(a => new Staff(Journal, Layout, a - embed))
            .Where(s => s.LastName.Length > 0 && (s.Shift == 0 || s.Contract is not null || ReadsAsDate(s.Address + s.Field("dateOfBirth"))))
            .ToList();
    }

    private bool ReadsAsDate(nint address)
    {
        Span<byte> date = stackalloc byte[4];
        if (!Process.TryReadBytes(address, date)) return false;
        int day = BitConverter.ToUInt16(date), year = BitConverter.ToUInt16(date[2..]);
        return year is > 1900 and < 2200 && day is >= 1 and <= 366;
    }

    /// <summary>Lists every club object (24k in a full database: men's and women's clubs and national teams' clubs).</summary>
    public IReadOnlyList<nint> FindClubs() =>
        Layout.Club.ClassName is { } cls && VtableOf(cls) is { } vt ? FindObjects(vt) : [];

    /// <summary>Every currency the game knows, one per name, with its rate against the stored base currency.</summary>
    public IReadOnlyList<CurrencyInfo> FindCurrencies() =>
        Layout.Currency.ClassName is { } cls && VtableOf(cls) is { } vt
            ? ReadCurrencies(FindObjects(vt))
            : [];

    // The save counter. FM's one GAME_UI object counts the saves loaded since the game started: loading a save (the same
    // one or another) adds one, saving does not. A reload can leave a player of the same ID at the same address, which
    // the per-object checks would let through, so every write also checks that the count has not moved since the lists
    // were read. Found in FMLibreEditor (docs/DEVELOPING.md, "When the game loads a save").
    private nint _gameUi;
    private long _loadsAtScan;

    /// <summary>True when the save counter was found, so a reload is noticed however the game lays out the new save.</summary>
    public bool WatchesSaves => _gameUi != 0;

    /// <summary>How many saves the game has loaded since it started, or null when the counter was not found or cannot be read.</summary>
    public long? SavesLoaded => _gameUi == 0 ? null : ReadLoads(_gameUi);

    /// <summary>
    /// False once the game has loaded a save since the lists were last read with <see cref="ScanAll"/>, or when the
    /// counter cannot be read any more. True when the counter was never found (the per-object checks still apply).
    /// </summary>
    public bool IsSameSave
    {
        get
        {
            nint gameUi = _gameUi;
            return gameUi == 0 || ReadLoads(gameUi) == Interlocked.Read(ref _loadsAtScan);
        }
    }

    private long? ReadLoads(nint gameUi)
    {
        Span<byte> count = stackalloc byte[8];
        int offset = Layout.GameUi!["loads"];
        if (!Process.TryReadBytes(gameUi + offset, count)) return null;
        return FmText.Pointer(Process, gameUi) == VtableOf(Layout.GameUi.ClassName!) ? BitConverter.ToInt64(count) : null;
    }

    private void ForgetSaveCounter() => _gameUi = 0;

    /// <summary>Picks the game's GAME_UI among the objects the heap scan found for its class, and notes its count.</summary>
    /// <param name="previous">The object found by the last scan, 0 for none.</param>
    /// <param name="before">Its count read before this scan's pass over the heap, if any.</param>
    private void WatchSaveCounter(IReadOnlyList<nint> candidates, nint previous, long? before)
    {
        // A plausible count only: a stale copy of the object left on the heap can hold anything.
        var sane = candidates.Where(a => ReadLoads(a) is >= 0 and < 1_000_000).ToList();
        nint gameUi = sane.Count == 1 ? sane[0] : PointedAtByModule(sane);
        if (gameUi != 0 && ReadLoads(gameUi) is { } loads)
        {
            Interlocked.Exchange(ref _loadsAtScan, gameUi == previous && before is { } b ? b : loads);
            _gameUi = gameUi;
        }
        else _gameUi = 0;
    }

    /// <summary>The one candidate that a static of the game module points at (the game keeps its GAME_UI in one), or 0.</summary>
    private nint PointedAtByModule(IReadOnlyList<nint> candidates)
    {
        if (candidates.Count == 0) return 0;
        var wanted = candidates.Select(a => (long)a).ToHashSet();
        var hits = new HashSet<long>();
        long start = Module.BaseAddress, end = start + Module.Size;
        foreach (var region in Process.GetWritableRegions().Where(r => r.Type == RegionType.Image && r.BaseAddress >= start && r.BaseAddress < end))
        {
            const int chunk = 1024 * 1024;
            var buffer = new byte[chunk];
            for (long offset = 0; offset < region.Size; offset += chunk)
            {
                int length = (int)Math.Min(chunk, region.Size - offset);
                if (!Process.TryReadBytes(region.BaseAddress + (nint)offset, buffer.AsSpan(0, length))) continue;
                foreach (long q in MemoryMarshal.Cast<byte, long>(buffer.AsSpan(0, length & ~7)))
                    if (wanted.Contains(q)) hits.Add(q);
            }
        }
        return hits.Count == 1 ? (nint)hits.First() : 0;
    }

    public void Dispose() => Process.Dispose();
}
