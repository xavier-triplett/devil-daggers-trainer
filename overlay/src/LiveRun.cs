// The run in play, read from the events the game writes down for its replay while you play.
//
//   the game's memory ──> LiveRun, the events tick by tick ──> LiveCoach ──> live-data.js ──> coach.html
//
// The game keeps those events unpacked and in one place, and only adds to them. What comes after the
// latest tick is left over from older runs, so nothing past the time on the clock is ever read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// Gigapede hits and gem-bearing skulls killed from repeat squid waves in a run in play.
/// </summary>
public sealed class LiveRun
{
    private const Int32 CST_DAGGER = 1, CST_GIGAPEDE = 12, CST_UNFINISHED = -1;

    private readonly Dictionary<Int32, Dagger> _daggers = [];
    private readonly Dictionary<Int32, Enemy> _byId = [];
    private readonly Dictionary<Int32, Boolean> _hasGushed = [];
    private readonly Dictionary<Int32, Int32> _regushHealth = [];
    private Int32 _id;

    /// <summary>
    /// How many whole ticks have been read.
    /// </summary>
    public Int32 Ticks { get; private set; }

    /// <summary>
    /// Gems dropped by Skull IIs and IIIs from a squid's second or later wave.
    /// </summary>
    public Int32 Farmed { get; private set; }

    /// <summary>
    /// Every Gigapede so far, in the order they came in.
    /// </summary>
    public List<Enemy> Gigapedes { get; } = [];

    /// <summary>
    /// Reads whole ticks and stops before one that isn't finished or can't be understood.
    /// </summary>
    /// <param name="events">What comes after the part read before.</param>
    /// <param name="until">The tick to stop at.</param>
    /// <returns>How many bytes were read.</returns>
    public Int32 Take(ReadOnlySpan<Byte> events, Int32 until)
    {
        Int32 read = 0;
        while (Ticks < until)
        {
            Int32 length = TickLength(events[read..]);
            if (length == CST_UNFINISHED)
            {
                break;
            }
            Add(events.Slice(read, length));
            read += length;
            Ticks++;
        }
        return read;
    }

    private Int32 TickLength(ReadOnlySpan<Byte> events)
    {
        Int32 at = 0;
        while (at < events.Length)
        {
            Int32 length = EventLength(events[at..]);
            if (length == CST_UNFINISHED || at + length > events.Length)
            {
                return CST_UNFINISHED;
            }
            Boolean ends = events[at] == Replay.CST_TICK;
            at += length;
            if (ends)
            {
                return at;
            }
        }
        return CST_UNFINISHED;
    }

    private Int32 EventLength(ReadOnlySpan<Byte> events)
    {
        // The first tick also holds the look speed.
        const Int32 CST_TICK_LENGTH = 13, CST_LOOK_SPEED_LENGTH = 4;
        switch (events[0])
        {
            case Replay.CST_SPAWN:
                Boolean known = events.Length > 1 && Replay.SpawnSize.ContainsKey(events[1]);
                return known ? 2 + Replay.SpawnSize[events[1]] : CST_UNFINISHED;
            case 0x01: return 11;
            case 0x02: return 23;
            case 0x04: return 11;
            case Replay.CST_HIT: return 13;
            case 0x06: return 1;
            case 0x07: return 29;
            case Replay.CST_TICK: return CST_TICK_LENGTH + (Ticks == 0 ? CST_LOOK_SPEED_LENGTH : 0);
            default: return CST_UNFINISHED;
        }
    }

    private void Add(ReadOnlySpan<Byte> tick)
    {
        // Counted from the start of the event.
        const Int32 CST_DAGGER_TYPE_AT = 31;
        for (Int32 at = 0; at < tick.Length; at += EventLength(tick[at..]))
        {
            ReadOnlySpan<Byte> one = tick[at..];
            if (one[0] == Replay.CST_SPAWN)
            {
                _id++;
                if (one[1] == CST_DAGGER)
                {
                    _daggers[_id] = new Dagger { Id = _id, Tick = Ticks, Type = one[CST_DAGGER_TYPE_AT] };
                }
                else if (one[1] == CST_GIGAPEDE)
                {
                    Enemy gigapede = new() { Id = _id, From = Ticks, Kind = Kind.Gigapede };
                    _byId[_id] = gigapede;
                    Gigapedes.Add(gigapede);
                }
                else
                {
                    TrackGush(one[1], one[2..]);
                }
            }
            else if (one[0] == Replay.CST_HIT)
            {
                Int32 target = BitConverter.ToInt32(one[1..]), by = BitConverter.ToInt32(one[5..]);
                if (!_daggers.TryGetValue(by, out Dagger? dagger))
                {
                    continue;
                }
                if (_byId.TryGetValue(target, out Enemy? hit))
                {
                    dagger.Part = BitConverter.ToInt32(one[9..]);
                    hit.Hits.Add((Ticks, dagger));
                }
                else if (_regushHealth.TryGetValue(target, out Int32 health))
                {
                    health -= dagger.Damage;
                    if (health <= 0)
                    {
                        _regushHealth.Remove(target);
                        Farmed++;
                    }
                    else
                    {
                        _regushHealth[target] = health;
                    }
                }
            }
        }
    }

    // Each Squid I or II releases one gem-bearing skull per wave. Skip the first one at spawn,
    // even if it lives longer than the skull from the next wave.
    private void TrackGush(Byte type, ReadOnlySpan<Byte> spawn)
    {
        Kind kind = Replay.KindOf(type, spawn);
        if (kind is Kind.SquidI or Kind.SquidII)
        {
            _hasGushed[_id] = false;
        }
        else if (kind is Kind.SkullII or Kind.SkullIII)
        {
            Int32 squid = BitConverter.ToInt32(spawn);
            if (!_hasGushed.TryGetValue(squid, out Boolean repeated))
            {
                return;
            }
            if (repeated)
            {
                _regushHealth[_id] = Enemy.BodyOf(kind).Health;
            }
            else
            {
                _hasGushed[squid] = true;
            }
        }
    }
}

/// <summary>
/// What is left of a Gigapede. Left holds the hits each segment can still take, from the head to the tail.
/// Missed are the places of the segments you scraped past.
/// </summary>
public sealed record Segments(Int32[] Left, Int32[] Missed)
{
    // A longer stretch between broken segments is one you haven't scraped yet. In 200 real scrapes
    // nine out of ten holes were at most 3 long.
    private const Int32 CST_LONGEST_HOLE = 5;
    // Neighbours often break a moment apart, so a hole only counts once you have moved on from it.
    private const Int32 CST_MOVED_ON_TICKS = 30;

    /// <summary>
    /// Works out what is left of a Gigapede.
    /// </summary>
    /// <param name="gigapede">The Gigapede with the hits on it.</param>
    /// <param name="now">The tick of a run in play, or null once the run is over.</param>
    /// <returns>Its segments.</returns>
    public static Segments Of(Enemy gigapede, Int32? now = null)
    {
        (Int32 health, Int32 parts, Boolean _) = gigapede.Body;
        Int32[] left = new Int32[parts], hitAt = new Int32[parts];
        Array.Fill(left, health);
        foreach ((Int32 tick, Dagger by) in gigapede.Hits)
        {
            if (by.Part < 0 || by.Part >= parts)
            {
                continue;
            }
            left[by.Part] = Math.Max(0, left[by.Part] - by.Damage);
            hitAt[by.Part] = tick;
        }

        List<Int32> missed = [];
        Int32 before = -1;
        for (Int32 part = 0; part < parts; part++)
        {
            if (left[part] > 0)
            {
                continue;
            }
            Int32 hole = part - before - 1;
            if (before >= 0 && hole is > 0 and <= CST_LONGEST_HOLE)
            {
                Int32 latest = hitAt[before..(part + 1)].Max();
                if (now == null || now - latest >= CST_MOVED_ON_TICKS)
                {
                    missed.AddRange(Enumerable.Range(before + 1, hole));
                }
            }
            before = part;
        }
        return new Segments(left, [.. missed]);
    }
}

// Published together so the counter can reject a previous run's count when the clock restarts.
internal sealed record FarmCount(Single Time, Int32 Kills);

/// <summary>
/// Follows the run in play and hands it to the gem counter and coach page a few times a second.
/// </summary>
public sealed class LiveCoach : IDisposable
{
    private const Int32 CST_WAIT_MS = 200, CST_BLOCK = 1 << 16;
    // The clock can run a tick ahead of the events.
    private const Int32 CST_BEHIND_TICKS = 1;

    private readonly Game _game;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;
    private readonly Byte[] _block = new Byte[CST_BLOCK];
    private readonly String _page = Path.Combine(Places.Data, "live-data.js");
    private LiveRun _run = new();
    private nint _start;
    private Int32 _offset, _failed;
    private Single _time;
    private Double _nextSearch, _writtenAt;
    private Boolean _shown;
    private String _last = "";

    public Action<String>? Log { get; init; }

    /// <summary>
    /// Starts following a game.
    /// </summary>
    /// <param name="game">The game. It has to stay open until this is disposed.</param>
    public LiveCoach(Game game)
    {
        _game = game;
        _thread = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
    }

    private void Work()
    {
        while (!_stop.Wait(CST_WAIT_MS))
        {
            Haul? haul = _game.InRun ? _game.Haul ?? _game.Look() : null;
            if (haul == null)
            {
                _game.Farm = null;
                if (_shown)
                {
                    _shown = !Write(haul: null);
                }
                _time = 0;
                continue;
            }
            Boolean followed = Follow(haul.Time);
            _game.Farm = followed && _game.Arena == "normal" ? new FarmCount(haul.Time, _run.Farmed) : null;
            _shown = true;
            Write(haul, followed);
        }
        if (_shown)
        {
            Write(haul: null);
        }
    }

    /// <summary>
    /// Reads the events up to a time on the clock.
    /// </summary>
    /// <param name="time">The seconds since the run began.</param>
    /// <returns>Whether the Gigapedes are up to date.</returns>
    private Boolean Follow(Single time)
    {
        const Int32 CST_FAILS = 5, CST_FIRST_TICKS = 10;
        const Double CST_SEARCH_GAP_MS = 5000;
        if (_time == 0 || time < _time)
        {
            _run = new LiveRun();
            _offset = 0;
        }
        _time = time;
        Int32 until = (Int32)Math.Round(time * 60) - CST_BEHIND_TICKS;
        if (until < CST_FIRST_TICKS)
        {
            return false;
        }
        if (_start != 0)
        {
            if (CatchUp(until))
            {
                _failed = 0;
                return true;
            }
            _failed++;
            if (_failed < CST_FAILS)
            {
                return false;
            }
            Log?.Invoke("lost the events of the run in play");
            _start = 0;
        }
        if (Game.Now < _nextSearch)
        {
            return false;
        }
        Search();
        _nextSearch = Game.Now + CST_SEARCH_GAP_MS;
        return false;
    }

    private Boolean CatchUp(Int32 until)
    {
        while (_run.Ticks < until)
        {
            if (!_game.Read(_start + _offset, _block))
            {
                return false;
            }
            Int32 read = _run.Take(_block, until);
            _offset += read;
            if (read == 0)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Looks for where the game keeps the events. Older runs can lie around too, but only the right one is still being added to.
    /// </summary>
    private void Search()
    {
        const Int32 CST_ADDED_MS = 150, CST_SAMPLE = 512;
        Double began = Game.Now;
        List<nint> found = _game.Find(Replay.EventsStart);
        foreach (nint start in found)
        {
            Haul? haul = _game.Look();
            if (haul == null)
            {
                return;
            }
            (_start, _offset, _run, _failed) = (start, 0, new LiveRun(), 0);
            if (CatchUp((Int32)Math.Round(haul.Time * 60) - CST_BEHIND_TICKS))
            {
                Byte[] before = new Byte[CST_SAMPLE], after = new Byte[CST_SAMPLE];
                Boolean read = _game.Read(_start + _offset, before);
                Boolean stopped = _stop.Wait(CST_ADDED_MS);
                read = read && !stopped && _game.Read(_start + _offset, after);
                if (read && !before.SequenceEqual(after))
                {
                    Log?.Invoke($"found the events of the run in play in {Game.Now - began:0} ms, {found.Count} place(s)");
                    return;
                }
            }
        }
        (_start, _offset, _run) = (0, 0, new LiveRun());
        Log?.Invoke($"no events of the run in play in {found.Count} place(s), looked for {Game.Now - began:0} ms");
    }

    /// <summary>
    /// Hands the run to the page, when something changed or the page could start to think the trainer is gone.
    /// </summary>
    /// <param name="haul">What you hold, or null when no run is in play.</param>
    /// <param name="followed">Whether the Gigapedes are up to date.</param>
    /// <returns>Whether the page has the latest.</returns>
    private Boolean Write(Haul? haul, Boolean followed = false)
    {
        const Double CST_ALIVE_MS = 1500;
        String state = StateOf(haul, followed);
        if (state == _last && Game.Now - _writtenAt < CST_ALIVE_MS)
        {
            return true;
        }
        try
        {
            File.WriteAllText(_page + ".new", $"live({DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},{state})");
            File.Move(_page + ".new", _page, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The browser can be reading it right now. The next look tries again.
            return false;
        }
        _last = state;
        _writtenAt = Game.Now;
        return true;
    }

    private String StateOf(Haul? haul, Boolean followed)
    {
        if (haul == null)
        {
            return "null";
        }
        Int32 now = _run.Ticks;
        var gigapedes = _run.Gigapedes.Select(gigapede =>
        {
            Segments segments = Segments.Of(gigapede, now);
            Int32? hitAt = gigapede.Hits.Count > 0 ? gigapede.Hits[^1].Tick : null;
            return new { segments.Left, segments.Missed, hitAt };
        });
        return JsonSerializer.Serialize(new { arena = _game.Arena, followed, haul.Gems, haul.Homing, lost = haul.Lost + haul.Eaten, gigapedes }, JsonSerializerOptions.Web);
    }
}
