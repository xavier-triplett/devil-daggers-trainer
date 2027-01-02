using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DevilDaggersTrainer;

// Where things are in Devil Daggers v3.2. Each system has its own build of the game, with its own numbers.
// The global is the stats block the game shares with outside tools. Clock and Alive are in that block,
// past the part that is the same everywhere.
public sealed partial record Layout(nint Global, nint PlayerType, Int32 Clock, Int32 Alive);

// A stretch of the game's memory.
public sealed record MemoryRange(nint From, nint To);

// Watches the running game. It only ever reads. How to reach its memory is in the file for each system.
public sealed unsafe partial class Game : IDisposable
{
    private const int StatsSize = 0x360, PlayerSize = 0x420;
    private const int Playing = 3;
    // In the stats block, as github.com/NoahStolk/ddinfo-tools reads it.
    private const Int32 CST_TIME = 0x34, CST_GEMS = 0x38, CST_HAND_GEMS = 0x4c, CST_HOMING = 0x50, CST_GEMS_DESPAWNED = 0x54, CST_GEMS_EATEN = 0x58;
    private const Double CST_COUNTER_LOOK_MS = 100;
    private static readonly byte[] Marker = "__ddstats__"u8.ToArray();

    private readonly byte[] _stats = new byte[StatsSize], _player = new byte[PlayerSize], _seen = new byte[PlayerSize];
    private readonly nint _handle;
    private readonly Layout _layout;
    private nint _playerAt;
    private float _time = -1, _pending = -1;
    private double _pendingAt, _nextScan, _movedAt, _endedAt, _nextLook, _watchedFor;
    private readonly byte[] _arena = new byte[16];
    private bool _readRecord, _forShotgun, _late, _followed;
    private Haul? _haul;
    private Double _nextCounterLook;
    private volatile bool _forHoming;

    public Process Process { get; }
    public Tracker Tracker { get; }
    public HomingTracker Homing { get; init; } = new();
    public View Shown => _forHoming ? Homing.Current : Tracker.Current;
    public Func<Boolean> LateShotgun { get; init; } = () => false;   // whether a late start gets the shotgun bar
    public Action<string>? Log;
    public Action<byte[]>? Finished;   // the replay of a run that just ended, or of your record when you watch it
    public volatile bool InSandbox;    // in a run, alive, in an arena that shows one of the bars
    public volatile bool InRun;        // in a run, alive, in any arena
    public volatile bool Ready;        // the shot timer has been found
    public volatile string Arena = "custom";   // the arena of the latest run
    public volatile string? ArenaHash;

    /// <summary>
    /// What you hold in a run of the normal game or from a late start, or null outside one.
    /// </summary>
    public Haul? Haul => Volatile.Read(ref _haul);

    // Read from the live replay on the coach thread. Null until the events are caught up.
    internal volatile FarmCount? Farm;

    /// <summary>
    /// Whether the game draws its gem counter. True when that can't be told.
    /// </summary>
    public volatile Boolean GemCounterShown = true;

    public static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    public Game(Process process, Tracker tracker, Layout? layout = null)
    {
        Process = process;
        Tracker = tracker;
        _handle = Open(process);
        try
        {
            _layout = layout ?? FindLayout();
        }
        catch
        {
            Close();
            throw;
        }
    }

    public void Dispose()
    {
        Close();
    }

    // One look at the game. Returns how long to wait before the next one, in ms.
    public double Poll()
    {
        nint stats = 0;
        if (!Read(_layout.Global, &stats, sizeof(nint)) || stats == 0 || !Read(stats, _stats) || !_stats.AsSpan(0, Marker.Length).SequenceEqual(Marker))
        {
            InSandbox = InRun = Ready = false;
            return 250;
        }
        int status = BitConverter.ToInt32(_stats, 0xf4);
        bool replay = _stats[0xa9] != 0, alive = _stats[_layout.Alive] != 0;
        bool wasRunning = InRun;
        InRun = status == Playing && alive && !replay;
        if (!_stats.AsSpan(0xd0, 16).SequenceEqual(_arena))
        {
            _stats.AsSpan(0xd0, 16).CopyTo(_arena);
            string hash = Convert.ToHexStringLower(_arena), arena = Arenas.NameOfHash(hash);
            ArenaHash = hash;
            _forShotgun = arena == "shotgun";
            _forHoming = arena == "homing";
            _late = Tracker.InFight = arena == Arenas.Late;
            _followed = arena is "normal" or Arenas.Late;
            Arena = arena;
        }
        InSandbox = InRun && (_forShotgun || _forHoming || (_late && LateShotgun()));
        Follow(InRun && _followed);
        Watching(replay);
        if (InRun) _endedAt = 0;
        else if (wasRunning && !replay) _endedAt = _nextLook = Now;
        else if (_endedAt > 0 && Now >= _nextLook) CollectReplay();
        if (!InSandbox)
        {
            if (_time >= 0) { _time = _pending = -1; Tracker.NewRun(); Homing.NewRun(); Log?.Invoke("run ended"); }
            return 20;
        }

        double now = Now;
        long type = 0;
        if (_playerAt == 0 || !Read(_playerAt, &type, sizeof(long)) || type != _layout.PlayerType)
        {
            _playerAt = 0;
            Ready = false;
            if (now < _nextScan) return 50;
            _playerAt = FindPlayer();
            _nextScan = Now + 500;
            if (_playerAt == 0) return 50;
            _movedAt = Now;
            _time = _pending = -1;
            Ready = true;
        }
        if (!Read(_playerAt, _player)) { _playerAt = 0; return 1; }

        float time = BitConverter.ToSingle(_stats, _layout.Clock);
        if (time == _time) return 1;
        // The game may be halfway through a tick, so use it once it has held still for a moment.
        if (time != _pending) { _pending = time; _pendingAt = now; return .4; }

        // An object left over from an earlier run never changes. Look again if that happens.
        if (!_player.AsSpan().SequenceEqual(_seen)) { _player.CopyTo(_seen, 0); _movedAt = now; }
        else if (now - _movedAt > 1500) { Log?.Invoke("player stopped changing, looking again"); _playerAt = 0; return 1; }

        if (time < _time) { Tracker.NewRun(); Homing.NewRun(); }
        int elapsed = _time < 0 || time < _time ? 1 : Math.Max(1, (int)Math.Round((time - _time) * 60));
        _time = time;
        float timer = BitConverter.ToSingle(_player, 0x34c);
        if (_forHoming) Homing.Tick(_pendingAt, elapsed, timer, shoot: BitConverter.ToInt32(_player, 0x104), homing: BitConverter.ToInt32(_player, 0x360));
        else Tracker.Tick(_pendingAt, elapsed, timer, BitConverter.ToInt32(_player, 0x100));
        return 1;
    }

    /// <summary>
    /// Keeps up with what you hold in a run of the normal game or from a late start, and whether the game shows its gem counter.
    /// </summary>
    /// <param name="followed">Whether such a run is in play.</param>
    private void Follow(Boolean followed)
    {
        if (!followed)
        {
            Farm = null;
            Volatile.Write(ref _haul, null);
            return;
        }
        Haul? held = _haul;
        Haul now = HaulIn(_stats);
        if (held == null || now.Time < held.Time)
        {
            Farm = null;
        }
        if (now != held)
        {
            Volatile.Write(ref _haul, now);
        }
        if (Now >= _nextCounterLook)
        {
            _nextCounterLook = Now + CST_COUNTER_LOOK_MS;
            GemCounterShown = CounterShown() ?? true;
        }
    }

    private static Haul HaulIn(Byte[] stats)
    {
        Single time = BitConverter.ToSingle(stats, CST_TIME);
        Int32 gems = BitConverter.ToInt32(stats, CST_GEMS), homing = BitConverter.ToInt32(stats, CST_HOMING);
        Int32 lost = BitConverter.ToInt32(stats, CST_GEMS_DESPAWNED), eaten = BitConverter.ToInt32(stats, CST_GEMS_EATEN), handGems = BitConverter.ToInt32(stats, CST_HAND_GEMS);
        return new Haul(time, gems, homing, lost, eaten, handGems);
    }

    /// <summary>
    /// Reads what you hold right now, in any arena. Other threads can use this while the game is polled.
    /// </summary>
    /// <returns>What you hold, or null when it can't be read.</returns>
    public Haul? Look()
    {
        Byte[] stats = new Byte[StatsSize];
        nint at = 0;
        if (!Read(_layout.Global, &at, sizeof(nint)) || at == 0 || !Read(at, stats))
        {
            return null;
        }
        return HaulIn(stats);
    }

    /// <summary>
    /// Finds every place in the game's memory that holds these bytes.
    /// </summary>
    /// <param name="wanted">The bytes to look for.</param>
    /// <returns>Where they are.</returns>
    public List<nint> Find(Byte[] wanted)
    {
        const Int32 CST_CHUNK = 1 << 22;
        List<nint> found = [];
        Byte[] chunk = new Byte[CST_CHUNK];
        foreach (MemoryRange range in Memory())
        {
            // Chunks overlap a little, so nothing is missed where one ends.
            for (nint from = range.From; from < range.To; from += chunk.Length - wanted.Length + 1)
            {
                Int32 size = (Int32)Math.Min(chunk.Length, range.To - from);
                Boolean read;
                fixed (Byte* into = chunk)
                {
                    read = Read(from, into, size);
                }
                if (!read)
                {
                    continue;
                }
                Int32 at = chunk.AsSpan(0, size).IndexOf(wanted);
                while (at >= 0)
                {
                    found.Add(from + at);
                    Int32 next = chunk.AsSpan(at + 1, size - at - 1).IndexOf(wanted);
                    at = next < 0 ? next : at + 1 + next;
                }
            }
        }
        return found;
    }

    // The game keeps the replay of the last run in memory for a while after it ends.
    private void CollectReplay()
    {
        _nextLook = Now + 150;
        if (Now - _endedAt > 8000) { _endedAt = 0; Log?.Invoke("no replay found for that run"); return; }
        nint at = (nint)BitConverter.ToInt64(_stats, 0x130);
        int size = BitConverter.ToInt32(_stats, 0x138);
        if (at == 0 || size is < 100 or > 30 << 20) return;
        byte[] replay = new byte[size];
        if (!Read(at, replay) || !replay.AsSpan(0, Replay.Marker.Length).SequenceEqual(Replay.Marker)) return;
        // It could still be an older one. The right one ends at the time on the clock.
        if (Math.Abs(BitConverter.ToSingle(replay, 18) - BitConverter.ToSingle(_stats, 0x34)) > .05f) return;
        _endedAt = 0;
        Finished?.Invoke(replay);
    }

    // Watching your own record on the leaderboard puts that run in memory, so it can be read too.
    private void Watching(bool replay)
    {
        bool mine = replay && BitConverter.ToInt32(_stats, 0x10) is var me && me > 0 && BitConverter.ToInt32(_stats, 0xac) == me;
        if (!mine) { _watchedFor = 0; _readRecord = false; return; }
        if (_watchedFor == 0) _watchedFor = Now;
        if (_readRecord || Now - _watchedFor < 1000) return;
        _readRecord = true;
        double began = Now;
        byte[]? found = FindRecord(_stats.AsSpan(0xb0, 32));
        Log?.Invoke($"looked for your record for {Now - began:0} ms, {(found == null ? "not found" : "found it")}");
        if (found != null) Finished?.Invoke(found);
    }

    private byte[]? FindRecord(ReadOnlySpan<byte> name)
    {
        int end = name.IndexOf((byte)0);
        byte[] wanted = [.. Replay.Leaderboard, .. BitConverter.GetBytes((short)(end < 0 ? name.Length : end)), .. end < 0 ? name : name[..end]];
        foreach ((nint from, nint to) in Memory())
        {
            byte[] chunk = new byte[(int)Math.Min(1 << 22, to - from)];
            for (nint at = from; at < to; at += chunk.Length - wanted.Length)
            {
                int size = (int)Math.Min(chunk.Length, to - at);
                fixed (byte* p = chunk) if (size < wanted.Length || !Read(at, p, size)) break;
                for (int i = 0, hit; (hit = chunk.AsSpan(i, size - i).IndexOf(wanted)) >= 0; i += hit + 1)
                {
                    nint start = at + i + hit;
                    byte[] run = new byte[(int)Math.Min(16 << 20, to - start)];
                    if (!Read(start, run)) continue;
                    // Half written copies lie around too. Only a whole one unpacks.
                    try { if (new Replay(run).Ticks.Count > 600) return Replay.Tidy(run); } catch (Exception e) when (e is System.IO.InvalidDataException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException) { }
                }
                if (size < chunk.Length) break;
            }
        }
        return null;
    }

    // Everything in the game's memory that starts with this type.
    private List<nint> Objects(nint type)
    {
        List<nint> found = [];
        byte[] chunk = new byte[1 << 22];
        foreach ((nint start, nint end) in Memory())
        {
            for (nint from = start; from < end; from += chunk.Length)
            {
                int size = (int)Math.Min(chunk.Length, end - from);
                fixed (byte* p = chunk) if (!Read(from, p, size)) continue;
                ReadOnlySpan<long> words = MemoryMarshal.Cast<byte, long>(chunk.AsSpan(0, size));
                for (int i = 0, hit; (hit = words[i..].IndexOf((long)type)) >= 0; i += hit + 1)
                    found.Add(from + (i + hit) * 8);
            }
        }
        return found;
    }

    private nint FindPlayer()
    {
        double began = Now;
        List<nint> found = Objects(_layout.PlayerType);
        found.RemoveAll(x => !LooksRight(x));
        nint best = found.Count == 1 ? found[0] : Liveliest(found);
        Log?.Invoke($"found {found.Count} player object(s) in {Now - began:0} ms, using {best:x}");
        return best;
    }

    private bool LooksRight(nint at)
    {
        byte[] b = new byte[PlayerSize];
        if (!Read(at, b)) return false;
        float timer = BitConverter.ToSingle(b, 0x34c);
        return timer is > -2 and < 2 && BitConverter.ToUInt32(b, 0x100) <= 2;
    }

    // Several can exist if the game kept old ones. The real one changes all the time.
    private nint Liveliest(List<nint> all)
    {
        if (all.Count == 0) return 0;
        byte[][] last = new byte[all.Count][];
        int[] changes = new int[all.Count];
        for (int round = 0; round < 8; round++)
        {
            for (int i = 0; i < all.Count; i++)
            {
                byte[] b = new byte[PlayerSize];
                if (!Read(all[i], b)) continue;
                if (last[i] != null && !b.AsSpan().SequenceEqual(last[i])) changes[i]++;
                last[i] = b;
            }
            Thread.Sleep(20);
        }
        int best = 0;
        for (int i = 1; i < changes.Length; i++) if (changes[i] > changes[best]) best = i;
        return changes[best] > 0 ? all[best] : 0;
    }

    /// <summary>
    /// Fills the array from the game's memory.
    /// </summary>
    /// <param name="at">Where to start.</param>
    /// <param name="into">What to fill.</param>
    /// <returns>Whether all of it could be read.</returns>
    public bool Read(nint at, byte[] into)
    {
        fixed (byte* p = into) return Read(at, p, into.Length);
    }
}
