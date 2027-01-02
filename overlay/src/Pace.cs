// Your best run in the normal game, moment by moment, so a run in play can be held up against it.
//
//   the game, live      gems and homing right now   ──┐
//                                                     ├──>  ahead or behind, drawn next to the gem counter
//   your best replay    gems and homing at that tick ──┘
using System;
using System.Linq;

namespace DevilDaggersTrainer;

/// <summary>
/// What you hold at a moment of a run in play. Lost counts the gems that disappeared before you picked them up.
/// Eaten counts the ones a spider got to first, which the game doesn't count as disappeared.
/// HandGems are the gems toward your hand with the ones an arena starts you with, and stay at 70 or 71 from level 3 on.
/// </summary>
public sealed record Haul(Single Time, Int32 Gems, Int32 Homing, Int32 Lost, Int32 Eaten, Int32 HandGems)
{
    private const Int32 CST_LEVEL_3 = 70;

    /// <summary>
    /// The number in the game's counter. From level 3 on it counts homing instead of gems.
    /// </summary>
    public Int32 Counter => HandGems >= CST_LEVEL_3 ? Homing : HandGems;
}

/// <summary>
/// How far a run in play is ahead of your best run at the same moment. Below 0 is behind.
/// Lost and Eaten are not a gap, they are how many gems the run in play has lost so far.
/// Gems is null without a comparison, and Lost is null when the counts are off. Farmed counts gem-bearing regush skulls killed in the normal game.
/// </summary>
public sealed record Gap(Int32? Gems, Int32 Homing, Boolean HasHoming, Int32? Lost, Int32 Eaten, Int32? Farmed = null);

/// <summary>
/// The gems and homing of one run, tick by tick.
/// </summary>
public sealed class Pace
{
    private const Int32 CST_TICKS = 60;

    private readonly Int32[] _gems, _homing;
    private readonly Int32 _gemsBeforeHoming;
    private readonly Gear[] _gear;

    /// <summary>
    /// The run it comes from.
    /// </summary>
    public String Key { get; }

    /// <summary>
    /// How long the run lasted, in ticks.
    /// </summary>
    public Int32 Ticks => _gems.Length - 1;

    private Pace(String key, Int32[] gems, Int32[] homing, Int32 gemsBeforeHoming, Gear[] gear)
    {
        Key = key;
        _gems = gems;
        _homing = homing;
        _gemsBeforeHoming = gemsBeforeHoming;
        _gear = gear;
    }

    /// <summary>
    /// Counts up a run. Homing is worked out the same way the coach does it.
    /// </summary>
    /// <param name="run">A finished run.</param>
    /// <returns>Its gems and homing at every tick.</returns>
    public static Pace Of(Replay run)
    {
        Int32 ticks = run.Ticks.Count;
        Int32[] gems = new Int32[ticks + 1], spent = new Int32[ticks + 1];
        // What happens during a tick counts once that tick is over.
        foreach (Int32 tick in run.PickedUp)
        {
            gems[Math.Min(tick + 1, ticks)]++;
        }
        foreach (Dagger dagger in run.Daggers.Where(dagger => dagger.SpendsHoming))
        {
            spent[Math.Min(dagger.Tick + 1, ticks)]++;
        }
        Int32 gemsBeforeHoming = Timeline.GemsBeforeHoming(run.Gear);
        for (Int32 t = 0; t <= ticks; t++)
        {
            if (t > 0)
            {
                gems[t] += gems[t - 1];
                spent[t] += spent[t - 1];
            }
        }
        (Int32[] homing, _) = Timeline.HomingOver(gems, spent, run.Gear);
        return new Pace(run.Key, gems, homing, gemsBeforeHoming, LateStart.GearOver(run));
    }

    /// <summary>
    /// What this run held at a second. After its end that is what it held last.
    /// </summary>
    /// <param name="second">The second of the run.</param>
    /// <returns>Its hand, with the gems or homing.</returns>
    public Gear GearAt(Int32 second)
    {
        return _gear[Math.Clamp(second, 0, _gear.Length - 1)];
    }

    /// <summary>
    /// Holds a run in play against this one at the same moment.
    /// </summary>
    /// <param name="now">What you hold right now.</param>
    /// <returns>How far ahead you are, or null once you have outlasted this run.</returns>
    public Gap? Against(Haul now)
    {
        Int32 tick = (Int32)(now.Time * CST_TICKS);
        if (tick < 0 || tick > Ticks)
        {
            return null;
        }
        // Homing only means something once either run has its level 3 hand.
        Boolean hasHoming = Math.Max(now.Gems, _gems[tick]) > _gemsBeforeHoming;
        return new Gap(now.Gems - _gems[tick], now.Homing - _homing[tick], hasHoming, now.Lost, now.Eaten);
    }
}
