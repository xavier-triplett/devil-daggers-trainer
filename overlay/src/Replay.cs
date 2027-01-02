using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DevilDaggersTrainer;

public enum Kind { SkullI = 1, SkullII, SkullIII, Spiderling, SkullIV, SquidI, SquidII, SquidIII, SpiderI, SpiderII, Centipede, Gigapede, Ghostpede, Leviathan, Thorn, Other }

public sealed class Dagger
{
    public int Id, Tick, Type, Target = -1, Part;
    public bool Shotgun;
    public Vector3 At, Way;
    public bool Homing => Type is 4 or 6 or 7;

    /// <summary>
    /// Whether firing it used up one of the homing daggers you were holding.
    /// </summary>
    public Boolean SpendsHoming => Type is 4 or 6;

    /// <summary>
    /// How much of an enemy's health one hit takes.
    /// </summary>
    public Int32 Damage => Homing ? 10 : 1;
    // Units a second, measured from real runs. Shotgun daggers fly a lot faster.
    public float Speed => Shotgun ? 75 : 53.5f;
}

// An enemy. The game writes down where each one is every 45 to 90 ticks, and which way some face.
public sealed class Enemy
{
    public int Id, From, Until;
    public int SpawnedBy = -1;   // the parent enemy's ID, or -1 for an arena spawn
    public int? KilledAt;
    public Kind Kind;
    public float Speed;
    public readonly List<(int Tick, Vector3 At)> Seen = [];
    public readonly Dictionary<int, Vector3> Facing = [];
    public readonly List<(int Tick, Dagger By)> Hits = [];
    private Vector3[] _going = [];

    public bool IsSkull => Kind <= Kind.SkullIV;
    public bool IsSquid => Kind is Kind.SquidI or Kind.SquidII or Kind.SquidIII;
    public bool IsPede => Kind is Kind.Centipede or Kind.Gigapede or Kind.Ghostpede;

    // When each separate part died, in order. A squid has a part for each gem, a centipede one for each segment.
    public readonly List<int> Breaks = [];

    // Health of one part, how many parts, and whether the parts are gems you have to aim for.
    public (int Health, int Parts, bool Gems) Body => BodyOf(Kind);
    internal static (int Health, int Parts, bool Gems) BodyOf(Kind kind) => kind switch
    {
        Kind.SkullI => (1, 1, false), Kind.SkullII => (5, 1, false), Kind.SkullIII => (10, 1, false), Kind.Spiderling => (3, 1, false), Kind.SkullIV => (100, 1, false),
        Kind.SquidI => (10, 1, true), Kind.SquidII => (10, 2, true), Kind.SquidIII => (30, 3, true), Kind.SpiderI => (25, 1, true), Kind.SpiderII => (200, 1, true),
        Kind.Centipede => (3, 25, true), Kind.Gigapede => (5, 50, true), Kind.Ghostpede => (10, 10, true), Kind.Leviathan => (250, 6, true), Kind.Thorn => (120, 1, false), _ => (0, 0, false),
    };

    // Every part that breaks leaves a gem, except on the skulls that never carry one.
    public bool HasGems => Kind is not (Kind.SkullI or Kind.Spiderling or Kind.SkullIV or Kind.Ghostpede or Kind.Leviathan or Kind.Thorn or Kind.Other);

    // Filled in between the recorded places with a smooth curve. Checked against 60,000 recorded
    // hits, this is off by about one skull width at worst.
    public (Vector3 At, Vector3 Going)? Where(int tick)
    {
        int i = Seen.Count - 1;
        while (i >= 0 && Seen[i].Tick > tick) i--;
        if (i < 0) return null;
        if (_going.Length != Seen.Count) WorkOutSpeeds();
        (int t0, Vector3 a) = Seen[i];
        if (i + 1 == Seen.Count)
        {
            if (!IsSkull) return (a, default);
            return tick - t0 > 60 ? null : (a + _going[i] * (tick - t0), _going[i]);
        }
        (int t1, Vector3 b) = Seen[i + 1];
        float span = t1 - t0, k = (tick - t0) / span, k2 = k * k, k3 = k2 * k;
        if (IsSkull && span > 70) return null;   // too far apart to know the path between
        Vector3 va = _going[i] * span, vb = _going[i + 1] * span;
        return ((2 * k3 - 3 * k2 + 1) * a + (k3 - 2 * k2 + k) * va + (3 * k2 - 2 * k3) * b + (k3 - k2) * vb,
            ((6 * k2 - 6 * k) * (a - b) + (3 * k2 - 4 * k + 1) * va + (3 * k2 - 2 * k) * vb) / span);
    }

    // Units a tick at each recorded place.
    private void WorkOutSpeeds()
    {
        Vector3[] going = new Vector3[Seen.Count];
        for (int i = 0; i < going.Length; i++)
        {
            if (IsSkull && Facing.TryGetValue(Seen[i].Tick, out Vector3 way)) { going[i] = way * Speed / 60; continue; }
            int a = Math.Max(0, i - 1), b = Math.Min(going.Length - 1, i + 1);
            if (Seen[b].Tick == Seen[a].Tick) continue;
            Vector3 v = (Seen[b].At - Seen[a].At) / (Seen[b].Tick - Seen[a].Tick);
            going[i] = IsSkull && a < i && b > i && v.Length() > 0 ? Vector3.Normalize(v) * Speed / 60 : v;
        }
        _going = going;
    }
}

public readonly record struct Input(bool Left, bool Right, bool Forward, bool Back, byte Jump, byte Shoot, short MouseX, short MouseY)
{
    public bool Moving => Left || Right || Forward || Back;
}

// A run the game wrote down. Format from github.com/NoahStolk/ddinfo-core.
public sealed class Replay
{
    public static readonly byte[] Marker = "ddrpl."u8.ToArray();
    public static readonly byte[] Leaderboard = "DF_RPL2"u8.ToArray();
    // What every run's events start with, and the events the live coach needs too.
    public static readonly byte[] EventsStart = Convert.FromHexString("0555700f1555700f1555700f15");
    public const byte CST_SPAWN = 0x00, CST_HIT = 0x05, CST_TICK = 0x09;
    public static readonly Dictionary<int, int> SpawnSize = new() { [1] = 30, [3] = 32, [4] = 32, [5] = 32, [6] = 45, [7] = 64, [12] = 64, [15] = 64, [8] = 16, [9] = 16, [10] = 28, [11] = 4, [13] = 20 };
    private static readonly DateTime GameBirthday = new(2016, 2, 18, 0, 0, 0, DateTimeKind.Utc);

    public DateTime Ended { get; }
    public float Time { get; }
    public float StartTime { get; init; }
    public float Began { get; }                    // the second on the clock at the start, above 0 after a late start
    public Gear Gear { get; } = new(Hand: 1, Gems: 0);   // what the arena gave you at the start
    public int Death { get; }
    public int Gems { get; }
    public int Kills { get; }
    public int DaggersFired { get; }
    public int DaggersHit { get; }
    public byte[] Arena { get; }
    public string Key { get; }
    public float LookSpeed { get; private set; }
    public int SkullGap { get; private set; } = 45; // ticks between the recorded places of a skull. Older versions of the game wrote them down half as often
    public bool Whole { get; private set; }         // has its ending, so nothing is cut off
    public string? Player { get; }                 // only on runs from the leaderboard
    public List<Input> Ticks { get; } = [];
    public List<Enemy> Enemies { get; } = [];
    public List<Dagger> Daggers { get; } = [];
    public List<(int Tick, Vector3 At)> Feet { get; } = [];
    public List<int> PickedUp { get; } = [];       // the tick of every gem collected
    public List<int> Dropped { get; } = [];        // the tick of every gem let loose by a kill

    public Replay(byte[] file)
    {
        if (file.Length < 100) throw new InvalidDataException("not a replay");
        if (file.AsSpan(0, 7).SequenceEqual(Leaderboard))
        {
            // What the leaderboard hands out. It has the events and almost nothing else.
            ReadEvents(Unpack(file, EventsAt(file)));
            if (!Whole) throw new InvalidDataException("the run is cut short");
            Player = Encoding.UTF8.GetString(file, 9, BitConverter.ToInt16(file, 7));
            (Time, Death, Arena, Gems) = (Ticks.Count / 60f, -1, [], PickedUp.Count);
            Key = $"record-{Convert.ToHexStringLower(MD5.HashData(file.AsSpan(0, 9 + BitConverter.ToInt16(file, 7))))[..8]}-{Ticks.Count}";
            return;
        }
        if (!file.AsSpan(0, 6).SequenceEqual(Marker)) throw new InvalidDataException("not a replay");
        long ended = BitConverter.ToInt64(file, 10);
        Ended = GameBirthday.AddSeconds(ended).ToLocalTime();
        Time = BitConverter.ToSingle(file, 18);
        StartTime = BitConverter.ToSingle(file, 22);
        DaggersFired = BitConverter.ToInt32(file, 26);
        Death = BitConverter.ToInt32(file, 30);
        Gems = BitConverter.ToInt32(file, 34);
        DaggersHit = BitConverter.ToInt32(file, 38);
        Kills = BitConverter.ToInt32(file, 42);
        Key = $"{ended:x}-{(int)(Time * 60)}";
        int at = 80 + BitConverter.ToInt32(file, 50), arena = BitConverter.ToInt32(file, at);
        Arena = file.AsSpan(at + 4, arena).ToArray();
        (Began, Gear) = (LateStart.StartOf(Arena), LateStart.GearOf(Arena));
        ReadEvents(Unpack(file, at + 8 + arena));
    }

    // A leaderboard run as found in memory, with whatever came after it cut off.
    public static byte[] Tidy(byte[] found)
    {
        int at = EventsAt(found);
        using MemoryStream tidy = new();
        tidy.Write(found, 0, at);
        using (ZLibStream zip = new(tidy, CompressionLevel.Optimal, true)) zip.Write(Unpack(found, at));
        return tidy.ToArray();
    }

    /// <summary>
    /// Unpacks the events of a run the way the game holds them while you play.
    /// </summary>
    /// <param name="file">The replay file.</param>
    /// <returns>The events.</returns>
    public static byte[] Events(byte[] file)
    {
        if (IsLeaderboard(file)) return Unpack(file, EventsAt(file)).ToArray();
        int at = 80 + BitConverter.ToInt32(file, 50), arena = BitConverter.ToInt32(file, at);
        return Unpack(file, at + 8 + arena).ToArray();
    }

    public static bool IsLeaderboard(ReadOnlySpan<byte> file) => file.StartsWith(Leaderboard);

    // After the marker, the name and one more short block.
    private static int EventsAt(byte[] file)
    {
        int name = BitConverter.ToInt16(file, 7);
        if (name is < 0 or > 64) throw new InvalidDataException("not a replay");
        int more = BitConverter.ToInt16(file, 9 + name);
        if (more is < 0 or > 1024) throw new InvalidDataException("not a replay");
        return 11 + name + more;
    }

    private static ReadOnlySpan<byte> Unpack(byte[] file, int at)
    {
        using ZLibStream unzip = new(new MemoryStream(file, at, file.Length - at), CompressionMode.Decompress);
        using MemoryStream data = new();
        byte[] block = new byte[1 << 16];
        // A run lifted out of memory has other things after it, and the unzipper complains when it gets there.
        try { for (int n; (n = unzip.Read(block)) > 0;) data.Write(block, 0, n); } catch (InvalidDataException) when (data.Length > 0) { }
        return data.GetBuffer().AsSpan(0, (int)data.Length);
    }

    private void ReadEvents(ReadOnlySpan<byte> d)
    {
        Dictionary<int, Enemy> enemies = [];
        Dictionary<int, Dagger> daggers = [];
        int id = 0, i = 0;
        while (i < d.Length)
        {
            int tick = Ticks.Count;
            byte what = d[i++];
            switch (what)
            {
                case CST_SPAWN:
                    int type = d[i++];
                    id++;
                    ReadOnlySpan<byte> s = d.Slice(i, SpawnSize[type]);
                    i += s.Length;
                    if (type == 1)
                    {
                        Dagger dagger = new() { Id = id, Tick = tick, At = Place(s[4..]), Way = Direction(s[10..]), Shotgun = s[28] != 0, Type = s[29] };
                        daggers[id] = dagger;
                        Daggers.Add(dagger);
                        break;
                    }
                    Enemy enemy = new() { Id = id, From = tick, Kind = KindOf(type, s), SpawnedBy = BitConverter.ToInt32(s) };
                    if (type == 6) { enemy.Speed = BitConverter.ToSingle(s[41..]); enemy.Seen.Add((tick, Place(s[5..]))); }
                    else if (type != 11) enemy.Seen.Add((tick, new Vector3(BitConverter.ToSingle(s[4..]), BitConverter.ToSingle(s[8..]), BitConverter.ToSingle(s[12..]))));
                    enemies[id] = enemy;
                    Enemies.Add(enemy);
                    break;
                case 0x01:
                    int who = BitConverter.ToInt32(d[i..]);
                    Vector3 place = Place(d[(i + 4)..]);
                    if (who == 0) Feet.Add((tick, place));
                    else if (enemies.TryGetValue(who, out Enemy? e) && e.Seen.Count > 0 && e.Seen[^1].Tick < tick) e.Seen.Add((tick, place));
                    i += 10;
                    break;
                case 0x02:
                    if (enemies.TryGetValue(BitConverter.ToInt32(d[i..]), out Enemy? turned)) turned.Facing[tick] = Direction(d[(i + 4)..]);
                    i += 22;
                    break;
                case 0x04: i += 10; break;
                case CST_HIT:
                    int a = BitConverter.ToInt32(d[i..]), b = BitConverter.ToInt32(d[(i + 4)..]);
                    if (daggers.TryGetValue(b, out Dagger? by) && enemies.TryGetValue(a, out Enemy? hit))
                    {
                        by.Target = a;
                        by.Part = BitConverter.ToInt32(d[(i + 8)..]);
                        hit.Hits.Add((tick, by));
                    }
                    else if (daggers.TryGetValue(a, out Dagger? gone) && gone.Target < 0) gone.Target = 0;
                    i += 12;
                    break;
                case 0x06: PickedUp.Add(tick); break;
                case 0x07: i += 28; break;
                case CST_TICK:
                    Ticks.Add(new Input(d[i] != 0, d[i + 1] != 0, d[i + 2] != 0, d[i + 3] != 0, d[i + 4], d[i + 5], BitConverter.ToInt16(d[(i + 7)..]), BitConverter.ToInt16(d[(i + 9)..])));
                    i += 11;
                    if (Ticks.Count == 1) { LookSpeed = BitConverter.ToSingle(d[i..]); i += 4; }
                    i++;
                    break;
                case 0x0b: i = d.Length; Whole = true; break;
                default: throw new InvalidDataException($"unknown event {what}");
            }
        }
        int[] gaps = [.. Enemies.Where(e => e.IsSkull).SelectMany(e => e.Seen.Skip(1).Select((s, i) => s.Tick - e.Seen[i].Tick)).Order()];
        if (gaps.Length > 0) SkullGap = gaps[gaps.Length / 2];
        foreach (Enemy e in Enemies) Settle(e);
        Dropped.Sort();
    }

    // Where the crosshair pointed each tick. The mouse adds up to it exactly.
    public Vector3[] Look()
    {
        Vector3[] look = new Vector3[Ticks.Count];
        // The run can start looking slightly up or down, so line it up with the first daggers.
        for (double tilt = 0, pass = 0; pass < 2; pass++)
        {
            double yaw = Math.PI, pitch = tilt;
            for (int i = 0; i < look.Length; i++)
            {
                yaw -= Ticks[i].MouseX * (double)LookSpeed;
                pitch = Math.Clamp(pitch + Ticks[i].MouseY * (double)LookSpeed, -1.5706, 1.5706);
                look[i] = new((float)(Math.Sin(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(Math.Cos(yaw) * Math.Cos(pitch)));
            }
            if (pass == 0)
            {
                double[] off = [.. Daggers.Where(d => !d.Homing && d.Tick < look.Length).Take(300).Select(d => Math.Asin(Math.Clamp(d.Way.Y, -1, 1)) - Math.Asin(look[d.Tick].Y)).Order()];
                if (off.Length > 0) tilt = off[off.Length / 2];
            }
        }
        return look;
    }

    // Where the player was, from where daggers left the hand and the places the game wrote down.
    public Func<int, Vector3> Eye()
    {
        List<(int Tick, Vector3 At)> known = [.. Daggers.Where(d => !d.Homing).GroupBy(d => d.Tick).Select(g => (g.Key, g.Aggregate(Vector3.Zero, (a, d) => a + d.At) / g.Count()))];
        known.AddRange(Feet.Select(p => (p.Tick, p.At + new Vector3(0, 1.6f, 0))));
        known.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        if (known.Count == 0) known.Add((0, new Vector3(0, 1.6f, 0)));
        return tick =>
        {
            int lo = 0, hi = known.Count - 1;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (known[mid].Tick <= tick) lo = mid; else hi = mid - 1; }
            (int t0, Vector3 a) = known[lo];
            if (lo + 1 >= known.Count || known[lo + 1].Tick == t0 || tick <= t0) return a;
            return Vector3.Lerp(a, known[lo + 1].At, (tick - t0) / (float)(known[lo + 1].Tick - t0));
        };
    }

    public static double Angle(Vector3 a, Vector3 b) => Math.Acos(Math.Clamp(Vector3.Dot(a, b) / (a.Length() * b.Length()), -1, 1)) * 180 / Math.PI;

    // When it died, or the last moment it was still around.
    private void Settle(Enemy e)
    {
        (int health, int parts, bool gems) = e.Body;
        int[] taken = new int[parts];
        foreach ((int tick, Dagger by) in parts > 0 ? e.Hits : [])
        {
            // Skulls are hurt anywhere. Everything else only on the right part.
            int part = gems ? by.Part : 0;
            if (part < 0 || part >= parts || taken[part] >= health) continue;
            if ((taken[part] += by.Damage) < health) continue;
            e.Breaks.Add(tick);
            if (e.HasGems) Dropped.Add(tick);
            if (e.Breaks.Count == parts) { e.KilledAt = tick; break; }
        }
        int last = e.Seen.Count > 0 ? e.Seen[^1].Tick : e.From;
        e.Until = e.KilledAt ?? (e.IsSkull ? last + SkullGap + 15 : Ticks.Count);
    }

    internal static Kind KindOf(int type, ReadOnlySpan<byte> spawn) => type switch
    {
        3 => Kind.SquidI, 4 => Kind.SquidII, 5 => Kind.SquidIII, 8 => Kind.SpiderI, 9 => Kind.SpiderII, 7 => Kind.Centipede, 12 => Kind.Gigapede, 15 => Kind.Ghostpede, 11 => Kind.Leviathan, 13 => Kind.Thorn,
        6 when spawn[4] is >= 1 and <= 5 => (Kind)spawn[4],
        _ => Kind.Other,
    };

    private static Vector3 Place(ReadOnlySpan<byte> d) => new Vector3(BitConverter.ToInt16(d), BitConverter.ToInt16(d[2..]), BitConverter.ToInt16(d[4..])) / 16;

    // The last row of the turn matrix points the way it flies.
    private static Vector3 Direction(ReadOnlySpan<byte> d)
    {
        Vector3 way = new(BitConverter.ToInt16(d[12..]), BitConverter.ToInt16(d[14..]), BitConverter.ToInt16(d[16..]));
        return way == default ? default : Vector3.Normalize(way);
    }
}
