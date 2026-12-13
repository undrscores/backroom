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
        int Add(ScanTarget t) { targets.Add(t); return targets.Count - 1; }

        var found = FindObjects(targets);
        int embed = staffAt is null ? 0 : Layout.Staff["nonPlayingData"];
        return new HeapScan(
            found[0].Select(a => new Player(Journal, Layout, a)).ToList(),
            staffAt is null ? [] : found[staffAt.Value].Select(a => new Staff(Journal, Layout, a - embed)).Where(s => s.LastName.Length > 0).ToList(),
            clubAt is null ? [] : found[clubAt.Value],
            currencyAt is null ? [] : ReadCurrencies(found[currencyAt.Value]));
    }

    private IReadOnlyList<CurrencyInfo> ReadCurrencies(IEnumerable<nint> addresses) =>
        addresses.Select(a => CurrencyInfo.FromRecord(Process, Layout, a))
            .Where(c => c.Name.Length > 0).DistinctBy(c => c.Name).OrderBy(c => c.Name).ToList();

    /// <summary>Lists every player in the loaded save.</summary>
    public IReadOnlyList<Player> FindPlayers() =>
        FindObjects(PlayerVtable, Layout.Player["playingData"], PlayingDataVtable)
            .Select(a => new Player(Journal, Layout, a))
            .ToList();

    /// <summary>
    /// Lists staff / non-players: every db::NON_PLAYING_DATA sits at a fixed offset inside its owner,
    /// so the owner starts that many bytes earlier. Unnamed placeholder records are skipped.
    /// </summary>
    public IReadOnlyList<Staff> FindStaff()
    {
        if (Layout.NonPlayingData.ClassName is not { } cls || VtableOf(cls) is not { } vt) return [];
        int embed = Layout.Staff["nonPlayingData"];
        return FindObjects(vt)
            .Select(a => new Staff(Journal, Layout, a - embed))
            .Where(s => s.LastName.Length > 0)
            .ToList();
    }

    /// <summary>Lists every club object (24k in a full database: men's and women's clubs and national teams' clubs).</summary>
    public IReadOnlyList<nint> FindClubs() =>
        Layout.Club.ClassName is { } cls && VtableOf(cls) is { } vt ? FindObjects(vt) : [];

    /// <summary>Every currency the game knows, one per name, with its rate against the stored base currency.</summary>
    public IReadOnlyList<CurrencyInfo> FindCurrencies() =>
        Layout.Currency.ClassName is { } cls && VtableOf(cls) is { } vt
            ? ReadCurrencies(FindObjects(vt))
            : [];

    public void Dispose() => Process.Dispose();
}
