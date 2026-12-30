using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;

namespace DevilDaggersTrainer;

// What to count, second by second. Everything up to Homing adds up over the run. The rest is how it stood at that moment.
public enum Count { Gems, Lost, Fired, Hit, Breaks, Shotguns, Moving, Behind, Ahead, HomingUsed, Homing, Skulls, Squids }

// A run boiled down to one row of numbers a second.
public sealed class Timeline
{
    public static readonly int Kinds = Enum.GetValues<Count>().Length;
    private const int GemLife = 600;      // loose gems are gone after 10 seconds
    private const double Degrees = 180 / Math.PI;

    private readonly int[][] _rows;

    public int Seconds => _rows[0].Length - 1;

    /// <summary>
    /// The second it had the level 4 hand, 0 when it started with it, or null when it never got there.
    /// </summary>
    public Int32? LevelFourAt { get; }

    private Timeline(int[][] rows, Int32? levelFourAt)
    {
        _rows = rows;
        LevelFourAt = levelFourAt;
    }

    public int this[Count what, int second] => _rows[(int)what][Math.Clamp(second, 0, Seconds)];

    public int Between(Count what, int from, int to) => this[what, to] - this[what, from];

    // The average of something like skulls alive, from one moment to another.
    public double Average(Count what, int from, int to)
    {
        to = Math.Min(to, Seconds);
        double sum = 0;
        for (int s = from; s <= to; s++) sum += this[what, s];
        return sum / Math.Max(1, to - from + 1);
    }

    // The first second something got this high, or null.
    public int? Reached(Count what, int goal)
    {
        int at = Array.FindIndex(_rows[(int)what], v => v >= goal);
        return at < 0 ? null : at;
    }

    public static Timeline Of(Replay run, List<double[]>? aim = null)
    {
        int seconds = run.Ticks.Count / 60;
        int[][] rows = [.. Enumerable.Range(0, Kinds).Select(_ => new int[seconds + 1])];
        void Add(Count what, int tick, int many = 1) { int s = tick / 60 + 1; if (s <= seconds) rows[(int)what][s] += many; }

        foreach (int tick in run.PickedUp) Add(Count.Gems, tick);
        foreach (int tick in LostGems(run)) Add(Count.Lost, tick);

        int last = -1000;
        bool rapid = false;
        foreach (IGrouping<int, Dagger> burst in run.Daggers.Where(d => !d.Homing).GroupBy(d => d.Tick))
        {
            if (burst.First().Shotgun) Add(Count.Shotguns, burst.Key);
            else
            {
                Add(Count.Fired, burst.Key, burst.Count());
                Add(Count.Hit, burst.Key, burst.Count(d => d.Target > 0));
            }
            // Letting go of rapid fire for a moment and then carrying on. Shotgun clicks don't count.
            if (rapid && !burst.First().Shotgun && burst.Key - last is >= 9 and < 90) Add(Count.Breaks, burst.Key);
            (last, rapid) = (burst.Key, !burst.First().Shotgun);
        }
        foreach ((int tick, double x, double y) in Aim(run))
        {
            Add(Count.Moving, tick);
            if (x < -1) Add(Count.Behind, tick);
            if (x > 1) Add(Count.Ahead, tick);
            aim?.Add([Math.Round(x, 2), Math.Round(y, 2)]);
        }
        foreach (Dagger d in run.Daggers) if (d.SpendsHoming) Add(Count.HomingUsed, d.Tick);

        for (Count what = 0; what < Count.Homing; what++)
            for (int s = 1; s <= seconds; s++) rows[(int)what][s] += rows[(int)what][s - 1];

        // Tick by tick, because a run can get to level 4 and fire homing within the same second.
        Int32[] gems = new Int32[seconds * 60 + 1], used = new Int32[seconds * 60 + 1];
        foreach (Int32 tick in run.PickedUp.Where(tick => tick + 1 < gems.Length)) gems[tick + 1]++;
        foreach (Dagger dagger in run.Daggers.Where(dagger => dagger.SpendsHoming && dagger.Tick + 1 < used.Length)) used[dagger.Tick + 1]++;
        for (Int32 t = 1; t < gems.Length; t++)
        {
            gems[t] += gems[t - 1];
            used[t] += used[t - 1];
        }
        (Int32[] homing, Int32? levelFour) = HomingOver(gems, used, run.Gear);
        for (Int32 s = 0; s <= seconds; s++) rows[(int)Count.Homing][s] = homing[s * 60];

        foreach (Enemy e in run.Enemies)
        {
            if (!e.IsSquid && (!e.IsSkull || e.Kind == Kind.Spiderling)) continue;
            int[] row = rows[(int)(e.IsSquid ? Count.Squids : Count.Skulls)];
            for (int s = (e.From + 59) / 60; s <= seconds && s * 60 < e.Until; s++) row[s]++;
        }
        return new Timeline(rows, (levelFour + 59) / 60);
    }

    /// <summary>
    /// Works out the homing held at every step of a run. Getting to 150 makes the hand level 4,
    /// which takes all 150 and starts again from 0.
    /// </summary>
    /// <param name="gems">The gems picked up so far, step by step.</param>
    /// <param name="used">The homing fired so far, step by step.</param>
    /// <param name="gear">What the arena gave at the start.</param>
    /// <returns>The homing at every step, and the step it got to level 4 if it did.</returns>
    public static (Int32[] Homing, Int32? LevelFourAt) HomingOver(Int32[] gems, Int32[] used, Gear gear)
    {
        const Int32 CST_LEVEL_4 = 150;
        Int32[] homing = new Int32[gems.Length];
        Int32 before = GemsBeforeHoming(gear);
        Int32? levelFourAt = gear.Hand >= 4 ? 0 : null;
        for (Int32 i = 0; i < gems.Length; i++)
        {
            Int32 held = gems[i] - before - used[i];
            if (levelFourAt == null && held >= CST_LEVEL_4)
            {
                levelFourAt = i;
                before += CST_LEVEL_4;
                held -= CST_LEVEL_4;
            }
            homing[i] = Math.Max(0, held);
        }
        return (homing, levelFourAt);
    }

    /// <summary>
    /// How many gems a run picks up before the next one is a homing dagger. Every gem after the 70th
    /// is one, and an arena can start you further along, or with homing already in hand.
    /// </summary>
    /// <param name="gear">What the arena gives you at the start.</param>
    /// <returns>The gems to go, below 0 when you start holding homing.</returns>
    public static Int32 GemsBeforeHoming(Gear gear)
    {
        const Int32 CST_NEVER = 1000000000;
        if (!gear.CollectsGems)
        {
            return CST_NEVER;
        }
        return gear.Hand switch { >= 3 => -gear.Gems, 2 => 60 - gear.Gems, _ => 70 - gear.Gems };
    }

    // The game doesn't say which gem was collected, so each pickup takes the one that has been out longest.
    public static List<int> LostGems(Replay run)
    {
        List<int> lost = [];
        Queue<int> loose = new();
        int next = 0;
        void Drop(int now)
        {
            while (next < run.Dropped.Count && run.Dropped[next] <= now) loose.Enqueue(run.Dropped[next++]);
            while (loose.TryPeek(out int at) && now - at > GemLife) lost.Add(loose.Dequeue());
        }
        foreach (int tick in run.PickedUp)
        {
            Drop(tick);
            // Nothing left lying around means a Spider was holding this one, so it wasn't lost after all.
            if (!loose.TryDequeue(out _) && lost.Count > 0) lost.RemoveAt(lost.Count - 1);
        }
        Drop(run.Ticks.Count);
        return lost;
    }

    // Every shot at a skull crossing the view, in skull widths from the spot it had to hit. Left of it is behind.
    private static List<(int Tick, double X, double Y)> Aim(Replay run)
    {
        List<(int, double, double)> all = [];
        if (run.SkullGap > 70) return all;   // an old recording, too rough to say where a skull was heading
        Vector3[] look = run.Look();
        Func<int, Vector3> eye = run.Eye();
        Enemy[] known = [.. run.Enemies.Where(e => Radius(e.Kind) > 0)];
        List<Enemy> near = [];
        int next = 0;
        foreach (IGrouping<int, Dagger> burst in run.Daggers.Where(d => !d.Homing).GroupBy(d => d.Tick))
        {
            int tick = Math.Min(burst.Key, look.Length - 1);
            while (next < known.Length && known[next].From <= tick) near.Add(known[next++]);
            near.RemoveAll(e => e.Until < tick);
            Vector3 from = eye(tick), way = look[tick];
            float speed = burst.First().Speed;
            double best = double.MaxValue, size = 0;
            Vector3 now = default, want = default;
            Enemy? target = null;
            foreach (Enemy e in near)
            {
                if (e.Where(tick) is not { } w) continue;
                Vector3 to = w.At - from, meet = to;
                for (int i = 0; i < 5; i++) meet = to + w.Going * 60 * (meet.Length() / speed);
                double wide = Math.Atan(Radius(e.Kind) / meet.Length()) * Degrees, off = Replay.Angle(way, meet) - wide;
                if (off >= best) continue;
                (best, size, target, now, want) = (off, wide, e, Vector3.Normalize(to), Vector3.Normalize(meet));
            }
            double lead = target == null ? 0 : Replay.Angle(now, want);
            if (target is not { IsSkull: true } || lead <= 5 || best > 15) continue;
            Vector3 along = Vector3.Normalize(want - now * Vector3.Dot(want, now)), across = Vector3.Cross(now, along);
            double given = Math.Atan2(Vector3.Dot(way, along), Vector3.Dot(way, now)) * Degrees;
            all.Add((tick, (given - lead) / size, Math.Asin(Math.Clamp(Vector3.Dot(way, across), -1, 1)) * Degrees / size));
        }
        return all;
    }

    private static float Radius(Kind kind) => kind switch
    {
        Kind.SkullI or Kind.Spiderling => 1.5f, Kind.SkullII => 1.9f, Kind.SkullIII => 2.4f, Kind.SkullIV => 3.5f,
        Kind.SquidI => 2.4f, Kind.SquidII => 2.9f, Kind.SquidIII => 6.8f, Kind.SpiderI => 5, Kind.SpiderII => 8, _ => 0,
    };

    public static void Save(string file, IReadOnlyCollection<Timeline> all)
    {
        using BinaryWriter to = new(new GZipStream(File.Create(file), CompressionLevel.SmallestSize));
        to.Write(all.Count);
        foreach (Timeline t in all)
        {
            to.Write(t.Seconds);
            foreach (int[] row in t._rows) for (int s = 0; s <= t.Seconds; s++) to.Write((short)(row[s] - (s > 0 ? row[s - 1] : 0)));
        }
    }

    public static List<Timeline> Load(Stream file)
    {
        using BinaryReader from = new(new GZipStream(file, CompressionMode.Decompress));
        List<Timeline> all = [];
        for (int n = from.ReadInt32(); n > 0; n--)
        {
            int seconds = from.ReadInt32();
            int[][] rows = [.. Enumerable.Range(0, Kinds).Select(_ => new int[seconds + 1])];
            foreach (int[] row in rows) for (int s = 0; s <= seconds; s++) row[s] = from.ReadInt16() + (s > 0 ? row[s - 1] : 0);
            // The file was made before level 4 was known to take the homing, so that part is worked out again.
            (rows[(int)Count.Homing], Int32? levelFour) = HomingOver(rows[(int)Count.Gems], rows[(int)Count.HomingUsed], new Gear(Hand: 1, Gems: 0));
            all.Add(new Timeline(rows, levelFour));
        }
        return all;
    }
}

// 21 runs from the official top 100, boiled down the same way as yours.
public static class Records
{
    public static readonly List<Timeline> All = Read();

    private static List<Timeline> Read()
    {
        using Stream? file = typeof(Records).Assembly.GetManifestResourceStream("records");
        return file == null ? [] : Timeline.Load(file);
    }

    // The middle of the pack, and the edges without the odd ones out. Only runs that got that far count.
    public static (double Low, double Mid, double High)? Range(int second, Func<Timeline, double> what)
    {
        double[] all = [.. All.Where(t => t.Seconds >= second).Select(what).Order()];
        return all.Length < 5 ? null : (all[all.Length / 10], all[all.Length / 2], all[^(all.Length / 10 + 1)]);
    }
}
