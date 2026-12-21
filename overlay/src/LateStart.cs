// Makes arenas that begin in the middle of a normal game. Everything comes from the game's own arena,
// with the enemies that are already gone taken out, the floor as small as it would be and the clock moved on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevilDaggersTrainer;

/// <summary>
/// An enemy and the second it comes in.
/// </summary>
public sealed record Arrival(Int32 Enemy, Double At);

/// <summary>
/// What you hold at the start. The gems are homing daggers from level 3 on.
/// </summary>
public sealed record Gear(Int32 Hand, Int32 Gems);

/// <summary>
/// A death to go back to, with everything needed to set up the moments before it.
/// </summary>
public sealed record DeathPoint(String Key, DateTime Ended, Double At, Int32 From, Gear Gear, IReadOnlyList<Arrival> Back);

/// <summary>
/// Builds arenas with a late start and finds the deaths to go back to.
/// </summary>
public static class LateStart
{
    public const Int32 CST_LATEST = 1000, CST_LEAD_IN = 30, CST_LEVIATHAN_AT = 350;
    private const Int32 CST_TILES = 51, CST_TILE_SIZE = 4, CST_TILES_AT = 36, CST_HEADER_SIZE = 40, CST_SPAWN_SIZE = 28;
    private const Int32 CST_SPAWNS_AT = CST_TILES_AT + CST_TILES * CST_TILES * sizeof(Single) + CST_HEADER_SIZE, CST_GEAR_SIZE = 9;
    private const Int32 CST_RADIUS_LAST_AT = 8, CST_RADIUS_FIRST_AT = 12, CST_SHRINK_AT = 16;
    private const Int32 CST_VERSION_WITH_START = 6, CST_NOTHING = -1, CST_LEVIATHAN = 4, CST_GIGAPEDE = 5, CST_GHOSTPEDE = 9;
    private const Int32 CST_TICKS = 60, CST_SHORTEST_RUN = 60;
    // Enough to get past 1500 seconds. Every wave is shorter than the one before.
    private const Int32 CST_WAVES = 70;
    // What came in this long before a late start is put back, because it would usually still be up.
    private const Int32 CST_STILL_UP = 15;
    // Leaves a moment to look around before the ones that were already there come in.
    private const Double CST_BREATH = 1;
    private const Double CST_SLACK = .05;
    // The gems it takes to get each hand, all counted from the start of the run.
    private const Int32 CST_LEVEL_2 = 10, CST_LEVEL_3 = 70, CST_LEVEL_4 = 220;

    /// <summary>
    /// Lists when every enemy comes in, with the loop at the end written out.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <returns>The enemies in order.</returns>
    public static List<Arrival> Schedule(Byte[] game)
    {
        Int32 count = BitConverter.ToInt32(game, CST_SPAWNS_AT - sizeof(Int32));
        List<Arrival> steps = [];
        for (Int32 i = 0; i < count; i++)
        {
            Int32 at = CST_SPAWNS_AT + i * CST_SPAWN_SIZE;
            steps.Add(new Arrival(BitConverter.ToInt32(game, at), BitConverter.ToSingle(game, at + sizeof(Int32))));
        }

        List<Arrival> all = [];
        Double now = 0;
        foreach (Arrival step in steps)
        {
            now += step.At;
            Add(all, step.Enemy, now);
        }
        // The game repeats everything from the last empty one, an eighth faster each time.
        // Every third time the Gigapede is a Ghostpede.
        List<Arrival> loop = [.. steps.Skip(Math.Max(0, steps.FindLastIndex(step => step.Enemy == CST_NOTHING)))];
        for (Int32 wave = 1; wave <= CST_WAVES; wave++)
        {
            foreach (Arrival step in loop)
            {
                now += step.At / (1 + wave / 8.0);
                Boolean ghost = wave % 3 == 2 && step.Enemy == CST_GIGAPEDE;
                Add(all, ghost ? CST_GHOSTPEDE : step.Enemy, now);
            }
        }
        return all;
    }

    private static void Add(List<Arrival> all, Int32 enemy, Double at)
    {
        if (enemy != CST_NOTHING)
        {
            all.Add(new Arrival(enemy, at));
        }
    }

    /// <summary>
    /// Makes an arena that begins at a later second of the normal game.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <param name="gear">What you hold.</param>
    /// <param name="back">The enemies that are already there.</param>
    /// <returns>The arena file.</returns>
    public static Byte[] Build(Byte[] game, Int32 from, Gear gear, IReadOnlyList<Arrival> back)
    {
        List<Arrival> coming = [.. back.Select(enemy => enemy with { At = from + CST_BREATH })];
        coming.AddRange(Schedule(game).Where(enemy => enemy.At > from + CST_SLACK));
        coming = [.. coming.OrderBy(enemy => enemy.At)];

        Byte[] top = game[..CST_SPAWNS_AT];
        Byte[] pattern = game[CST_SPAWNS_AT..(CST_SPAWNS_AT + CST_SPAWN_SIZE)];
        BitConverter.TryWriteBytes(top.AsSpan(0), CST_VERSION_WITH_START);
        ShrinkFloor(top, from);
        BitConverter.TryWriteBytes(top.AsSpan(CST_SPAWNS_AT - sizeof(Int32)), coming.Count + 1);

        using MemoryStream arena = new();
        arena.Write(top);
        Double before = from;
        foreach (Arrival enemy in coming)
        {
            Write(arena, pattern, enemy.Enemy, enemy.At - before);
            before = enemy.At;
        }
        // The game starts over from the last empty one. A long wait there keeps it from doing that.
        Write(arena, pattern, CST_NOTHING, wait: 36000);
        arena.WriteByte((Byte)gear.Hand);
        arena.Write(BitConverter.GetBytes(gear.Gems));
        arena.Write(BitConverter.GetBytes((Single)from));
        return arena.ToArray();
    }

    private static void Write(Stream arena, Byte[] pattern, Int32 enemy, Double wait)
    {
        Byte[] spawn = [.. pattern];
        BitConverter.TryWriteBytes(spawn.AsSpan(0), enemy);
        BitConverter.TryWriteBytes(spawn.AsSpan(sizeof(Int32)), (Single)wait);
        arena.Write(spawn);
    }

    /// <summary>
    /// Makes the floor as small as it would be by then. The game only shrinks it from the moment a run begins.
    /// </summary>
    /// <param name="top">The part of the arena with the floor in it.</param>
    /// <param name="from">The second to begin at.</param>
    private static void ShrinkFloor(Byte[] top, Int32 from)
    {
        Single last = BitConverter.ToSingle(top, CST_RADIUS_LAST_AT), first = BitConverter.ToSingle(top, CST_RADIUS_FIRST_AT), speed = BitConverter.ToSingle(top, CST_SHRINK_AT);
        for (Int32 i = 0; i < CST_TILES * CST_TILES; i++)
        {
            Double x = i % CST_TILES - CST_TILES / 2, z = i / CST_TILES - CST_TILES / 2;
            Double away = Math.Sqrt(x * x + z * z) * CST_TILE_SIZE;
            if (away <= last)
            {
                continue;
            }
            // A tile at the edge doesn't vanish. It sinks a quarter of a unit every second.
            Double sunk = Math.Max(0, from - Math.Max(0, first - away) / speed) / 4;
            Int32 at = CST_TILES_AT + i * sizeof(Single);
            BitConverter.TryWriteBytes(top.AsSpan(at), (Single)(BitConverter.ToSingle(top, at) - sunk));
        }
        BitConverter.TryWriteBytes(top.AsSpan(CST_RADIUS_FIRST_AT), Math.Max(last, first - speed * from));
    }

    /// <summary>
    /// Picks the enemies that would usually still be up at a late start.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <param name="leviathan">Whether the Leviathan is still alive.</param>
    /// <returns>The enemies to put back.</returns>
    public static List<Arrival> StillUp(Byte[] game, Int32 from, Boolean leviathan)
    {
        return [.. Schedule(game).Where(enemy => enemy.At <= from + CST_SLACK && IsStillUp(enemy, from, leviathan))];
    }

    private static Boolean IsStillUp(Arrival enemy, Int32 from, Boolean leviathan)
    {
        return enemy.Enemy == CST_LEVIATHAN ? leviathan : enemy.At > from - CST_STILL_UP;
    }

    /// <summary>
    /// Works out the hand you would have at a late start without farming and without missing a gem.
    /// The enemies that are put back still hold theirs, so those don't count yet.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <param name="homing">The homing to hold once the hand is far enough along to have any.</param>
    /// <returns>Your gear.</returns>
    public static Gear GearWithoutFarming(Byte[] game, Int32 from, Int32 homing)
    {
        // The Leviathan has no gems, so it doesn't matter here whether it is still alive.
        Int32 gems = Schedule(game).Where(enemy => enemy.At <= from + CST_SLACK && !IsStillUp(enemy, from, leviathan: false)).Sum(enemy => GemsWithoutFarming(enemy.Enemy));
        return gems switch
        {
            < CST_LEVEL_2 => new Gear(Hand: 1, gems),
            < CST_LEVEL_3 => new Gear(Hand: 2, gems - CST_LEVEL_2),
            // With more homing than this it would be a level 4 hand.
            < CST_LEVEL_4 => new Gear(Hand: 3, Math.Min(homing, CST_LEVEL_4 - CST_LEVEL_3 - 1)),
            _ => new Gear(Hand: 4, homing),
        };
    }

    /// <summary>
    /// The gems an enemy is good for when it dies right away. A Squid I or II still gets one skull with a gem out.
    /// </summary>
    /// <param name="enemy">Its number in the arena file.</param>
    /// <returns>The gems.</returns>
    private static Int32 GemsWithoutFarming(Int32 enemy)
    {
        return enemy switch
        {
            0 => 2,                 // Squid I
            1 => 3,                 // Squid II
            2 => 25,                // Centipede
            3 or 8 => 1,            // Spider I and II
            CST_GIGAPEDE => 50,
            6 => 3,                 // Squid III
            _ => 0,
        };
    }

    /// <summary>
    /// What the record runs hold at a second. The latest seconds too few of them reach use the last known one.
    /// </summary>
    /// <param name="second">The second of the run.</param>
    /// <returns>The hand in the middle of the record runs, with the middle of what the runs with that hand hold.</returns>
    public static Gear RecordGear(Int32 second)
    {
        for (Int32 at = second; at > 0; at--)
        {
            if (Records.Range(at, run => HandAt(run, at)) is not var (_, middle, _))
            {
                continue;
            }
            Int32 hand = (Int32)middle;
            Int32[] held = [.. Records.All.Where(run => run.Seconds >= at && HandAt(run, at) == hand).Select(run => HeldAt(run, at, hand)).Order()];
            return new Gear(hand, held[held.Length / 2]);
        }
        return new Gear(Hand: 1, Gems: 0);
    }

    private static Int32 HandAt(Timeline run, Int32 second)
    {
        // Level 4 stays once you have it, however much homing you spend after.
        if (run.Reached(Count.Homing, CST_LEVEL_4 - CST_LEVEL_3) <= second)
        {
            return 4;
        }
        return run[Count.Gems, second] switch { < CST_LEVEL_2 => 1, < CST_LEVEL_3 => 2, _ => 3 };
    }

    private static Int32 HeldAt(Timeline run, Int32 second, Int32 hand)
    {
        return hand switch
        {
            1 => run[Count.Gems, second],
            2 => run[Count.Gems, second] - CST_LEVEL_2,
            _ => run[Count.Homing, second],
        };
    }

    /// <summary>
    /// Reads what an arena gives you at the start.
    /// </summary>
    /// <param name="arena">An arena file.</param>
    /// <returns>Your gear, or an empty hand for an arena that doesn't say.</returns>
    public static Gear GearOf(ReadOnlySpan<Byte> arena)
    {
        if (arena.Length < CST_SPAWNS_AT + CST_GEAR_SIZE || BitConverter.ToInt32(arena) != CST_VERSION_WITH_START)
        {
            return new Gear(Hand: 1, Gems: 0);
        }
        ReadOnlySpan<Byte> gear = arena[^CST_GEAR_SIZE..];
        return new Gear(gear[0], BitConverter.ToInt32(gear[1..]));
    }

    /// <summary>
    /// Changes what an arena gives you at the start.
    /// </summary>
    /// <param name="arena">An arena file that says what it gives you.</param>
    /// <param name="gear">What to give instead.</param>
    /// <returns>The changed arena file.</returns>
    public static Byte[] WithGear(Byte[] arena, Gear gear)
    {
        Byte[] changed = [.. arena];
        Span<Byte> at = changed.AsSpan(changed.Length - CST_GEAR_SIZE);
        at[0] = (Byte)gear.Hand;
        BitConverter.TryWriteBytes(at[1..], gear.Gems);
        return changed;
    }

    /// <summary>
    /// Reads the second an arena begins at.
    /// </summary>
    /// <param name="arena">An arena file.</param>
    /// <returns>The second, or 0 for an arena that doesn't say.</returns>
    public static Single StartOf(ReadOnlySpan<Byte> arena)
    {
        Boolean says = arena.Length >= CST_SPAWNS_AT + CST_GEAR_SIZE && BitConverter.ToInt32(arena) == CST_VERSION_WITH_START;
        return says ? BitConverter.ToSingle(arena[^sizeof(Single)..]) : 0;
    }

    /// <summary>
    /// Works out how to get back to the moments before a death.
    /// </summary>
    /// <param name="run">A run in the normal game or from a late start.</param>
    /// <param name="ended">When it was played.</param>
    /// <returns>The death, or null when the run was too short to be worth it.</returns>
    public static DeathPoint? DeathOf(Replay run, DateTime ended)
    {
        Double start = run.Began, died = start + run.Ticks.Count / (Double)CST_TICKS;
        if (died < CST_SHORTEST_RUN)
        {
            return null;
        }
        // A late start needs a few seconds for the ones it puts back to be there again.
        Double earliest = start > 0 ? start + 2 * CST_BREATH : 0;
        Int32 from = (Int32)Math.Max(earliest, died - CST_LEAD_IN), tick = (Int32)((from - start) * CST_TICKS);
        List<Arrival> back = [];
        foreach (Enemy enemy in run.Enemies.Where(enemy => enemy.From <= tick + 2))
        {
            Int32 code = Code(enemy.Kind), parts = enemy.Body.Parts;
            // It comes back whole, so one that was mostly broken already would be harder than it was.
            Boolean mostlyWhole = enemy.Breaks.Count(broke => broke <= tick) * 2 <= parts;
            if (code != CST_NOTHING && mostlyWhole && !(enemy.KilledAt <= tick))
            {
                back.Add(new Arrival(code, from));
            }
        }
        return new DeathPoint(run.Key, ended, died, from, GearAt(run, tick), back);
    }

    /// <summary>
    /// Works out what you were holding at a moment of a run.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>Your gear then.</returns>
    private static Gear GearAt(Replay run, Int32 tick)
    {
        Int32 daggers = run.Daggers.LastOrDefault(dagger => dagger.Tick <= tick && !dagger.Homing)?.Type ?? 0;
        // The game numbers the level 3 homing dagger in between, so level 4 is the fifth kind.
        Int32 hand = daggers switch { 1 or 2 or 3 => daggers, 5 => 4, _ => run.Gear.Hand };
        Timeline line = Timeline.Of(run);
        Int32 second = tick / CST_TICKS, gems = line[Count.Gems, second];
        if (run.Gear.Hand <= 2)
        {
            // The second hand starts with the ten gems it takes to get it.
            gems += run.Gear.Gems + (run.Gear.Hand == 2 ? 10 : 0);
        }
        return hand switch
        {
            1 => new Gear(hand, Math.Clamp(gems, 0, 9)),
            2 => new Gear(hand, Math.Clamp(gems - 10, 0, 59)),
            3 => new Gear(hand, Math.Clamp(line[Count.Homing, second], 0, 149)),
            _ => new Gear(hand, line[Count.Homing, second]),
        };
    }

    /// <summary>
    /// The number the arena file uses for an enemy.
    /// </summary>
    /// <param name="kind">The enemy in a replay.</param>
    /// <returns>Its number, or -1 for the ones an arena can't bring in.</returns>
    private static Int32 Code(Kind kind)
    {
        return kind switch
        {
            Kind.SquidI => 0,
            Kind.SquidII => 1,
            Kind.Centipede => 2,
            Kind.SpiderI => 3,
            Kind.Leviathan => CST_LEVIATHAN,
            Kind.Gigapede => CST_GIGAPEDE,
            Kind.SquidIII => 6,
            Kind.Thorn => 7,
            Kind.SpiderII => 8,
            Kind.Ghostpede => CST_GHOSTPEDE,
            _ => CST_NOTHING,
        };
    }
}
