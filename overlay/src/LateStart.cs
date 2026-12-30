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
public sealed record Gear(Int32 Hand, Int32 Gems)
{
    /// <summary>
    /// The number of gems that turns collecting them off. The hand never changes and never gets any homing.
    /// </summary>
    public const Int32 CST_NO_GEMS = Int32.MinValue;

    public Boolean CollectsGems => Gems != CST_NO_GEMS;
}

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
    /// <param name="hasFirst">Whether those that come in at that very second are among them.</param>
    /// <returns>The arena file.</returns>
    public static Byte[] Build(Byte[] game, Int32 from, Gear gear, IReadOnlyList<Arrival> back, Boolean hasFirst)
    {
        List<Arrival> coming = [.. back.Select(enemy => enemy with { At = from + CST_BREATH })];
        coming.AddRange(Schedule(game).Where(enemy => hasFirst ? enemy.At > from + CST_SLACK : !IsBefore(enemy, from)));
        // An enemy due at the start can be a hair early after adding up all the waits.
        coming = [.. coming.Select(enemy => enemy with { At = Math.Max(from, enemy.At) }).OrderBy(enemy => enemy.At)];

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

    /// <summary>
    /// Makes the Gigapede scrapes with your own size of the waves and time in between. They keep coming.
    /// </summary>
    /// <param name="scrapes">The scrapes that come with the trainer, for the floor.</param>
    /// <param name="gear">What you hold.</param>
    /// <param name="atOnce">How many come in together.</param>
    /// <param name="gap">The seconds from one wave to the next.</param>
    /// <returns>The arena file.</returns>
    public static Byte[] Gigapedes(Byte[] scrapes, Gear gear, Int32 atOnce, Int32 gap)
    {
        const Int32 CST_FIRST_AT = 3, CST_KEEP_COMING_FOR = 1500;
        // One wave more than fits, because the game starts over right after the last one.
        Int32 coming = ((CST_KEEP_COMING_FOR + gap - 1) / gap + 1) * atOnce;
        Byte[] top = scrapes[..CST_SPAWNS_AT];
        Byte[] pattern = scrapes[CST_SPAWNS_AT..(CST_SPAWNS_AT + CST_SPAWN_SIZE)];
        BitConverter.TryWriteBytes(top.AsSpan(CST_SPAWNS_AT - sizeof(Int32)), coming);

        using MemoryStream arena = new();
        arena.Write(top);
        for (Int32 i = 0; i < coming; i++)
        {
            // Only the first of a wave waits. The rest come in with it.
            Int32 wait = i == 0 ? CST_FIRST_AT : i % atOnce == 0 ? gap : 0;
            Write(arena, pattern, CST_GIGAPEDE, wait);
        }
        arena.WriteByte((Byte)gear.Hand);
        arena.Write(BitConverter.GetBytes(gear.Gems));
        arena.Write(BitConverter.GetBytes(0f));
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
    /// Finds the Leviathan when it came in before a late start. Nothing else from before is ever put back.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <returns>The Leviathan, or nothing when it hasn't come in yet.</returns>
    public static List<Arrival> Leviathan(Byte[] game, Int32 from)
    {
        return [.. Schedule(game).Where(enemy => enemy.Enemy == CST_LEVIATHAN && IsBefore(enemy, from))];
    }

    private static Boolean IsBefore(Arrival enemy, Int32 from)
    {
        return enemy.At < from - CST_SLACK;
    }

    /// <summary>
    /// Works out the hand you would have at a late start without farming and without missing a gem.
    /// Everything from before the start counts as killed.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <param name="homing">The homing to hold once the hand is far enough along to have any.</param>
    /// <returns>Your gear.</returns>
    public static Gear GearWithoutFarming(Byte[] game, Int32 from, Int32 homing)
    {
        Gear gear = GearWithFarming(game, from, farmed: 0);
        return gear.Hand switch
        {
            < 3 => gear,
            // With more homing than this it would be a level 4 hand.
            3 => new Gear(Hand: 3, Math.Min(homing, CST_LEVEL_4 - CST_LEVEL_3 - 1)),
            _ => new Gear(gear.Hand, homing),
        };
    }

    /// <summary>
    /// Works out what you would hold at a late start after farming some gems, without missing any or letting go of homing.
    /// </summary>
    /// <param name="game">The game's own arena.</param>
    /// <param name="from">The second to begin at.</param>
    /// <param name="farmed">The gems farmed by then, on top of those the enemies are good for when they die right away.</param>
    /// <returns>Your gear.</returns>
    public static Gear GearWithFarming(Byte[] game, Int32 from, Int32 farmed)
    {
        Int32 gems = farmed + Schedule(game).Where(enemy => IsBefore(enemy, from)).Sum(enemy => GemsWithoutFarming(enemy.Enemy));
        return gems switch
        {
            < CST_LEVEL_2 => new Gear(Hand: 1, gems),
            < CST_LEVEL_3 => new Gear(Hand: 2, gems - CST_LEVEL_2),
            // Every gem from here on is a homing dagger. Level 4 takes the 150 that got you there and starts again from 0.
            < CST_LEVEL_4 => new Gear(Hand: 3, gems - CST_LEVEL_3),
            _ => new Gear(Hand: 4, gems - CST_LEVEL_4),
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
        return new DeathPoint(run.Key, ended, died, from, GearAt(run, Timeline.Of(run), tick), back);
    }

    /// <summary>
    /// Works out what you were holding at every second of a run.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <returns>Your gear, second by second.</returns>
    public static Gear[] GearOver(Replay run)
    {
        Timeline line = Timeline.Of(run);
        return [.. Enumerable.Range(0, line.Seconds + 1).Select(second => GearAt(run, line, second * CST_TICKS))];
    }

    /// <summary>
    /// Works out what you were holding at a moment of a run.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="line">The same run second by second.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>Your gear then.</returns>
    private static Gear GearAt(Replay run, Timeline line, Int32 tick)
    {
        Int32 daggers = run.Daggers.LastOrDefault(dagger => dagger.Tick <= tick && !dagger.Homing)?.Type ?? 0;
        // The game numbers the level 3 homing dagger in between, so level 4 is the fifth kind.
        Int32 hand = daggers switch { 1 or 2 or 3 => daggers, 5 => 4, _ => run.Gear.Hand };
        Int32 second = tick / CST_TICKS, gems = line[Count.Gems, second];
        if (hand >= 3)
        {
            // The homing starts again from 0 at level 4, so the hand has to change at the same moment as the count.
            hand = line.LevelFourAt <= second ? 4 : 3;
        }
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
