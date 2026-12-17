// The homing release gauge. It names a number, you hold the right button and let go when you think
// that many homing daggers are out, and the game's own count says how close you were.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// How many ticks to hold for a certain number of daggers, from the fewest to the most.
/// </summary>
public sealed record HoldWindow(Int32 Lo, Int32 Hi);

/// <summary>
/// The numbers the gauge can ask for, as you typed them. "12" is always 12, "5 to 30" is anything between, "10 12 20" is one of those.
/// </summary>
public sealed class HomingNumbers
{
    public const String CST_USUAL = "5 to 30";
    // The shortest stream lets out 3, because letting go adds 2 to the first one.
    public const Int32 CST_FEWEST = 3, CST_MOST = 99;

    private readonly Int32[] _all;

    public String Text { get; }
    public Int32 Highest => _all.Max();

    private HomingNumbers(String text, Int32[] all)
    {
        Text = text;
        _all = all;
    }

    /// <summary>
    /// Reads what was typed.
    /// </summary>
    /// <param name="text">A number, a range or a list.</param>
    /// <returns>The numbers, or null when there are none in it that can be done.</returns>
    public static HomingNumbers? Parse(String text)
    {
        // Anything with more than three digits is past the limit anyway, and might not fit in a number.
        IEnumerable<Int32> found = Regex.Matches(text, @"\d+").Select(m => m.Length > 3 ? CST_MOST : Int32.Parse(m.Value, CultureInfo.InvariantCulture));
        Int32[] typed = [.. found.Select(n => Math.Clamp(n, CST_FEWEST, CST_MOST)).Distinct()];
        if (typed.Length == 0)
        {
            return null;
        }
        Boolean range = typed.Length == 2 && Regex.IsMatch(text, @"\d\s*(to|-)\s*\d", RegexOptions.IgnoreCase);
        if (!range)
        {
            return new HomingNumbers(String.Join(" ", typed), typed);
        }
        Int32 low = typed.Min(), high = typed.Max();
        return new HomingNumbers($"{low} to {high}", [.. Enumerable.Range(low, high - low + 1)]);
    }

    /// <summary>
    /// Picks the next number to ask for.
    /// </summary>
    /// <param name="last">The one before, which isn't repeated unless it is the only one.</param>
    /// <param name="random">Where the chance comes from.</param>
    /// <returns>The number.</returns>
    public Int32 Next(Int32 last, Random random)
    {
        Int32[] others = [.. _all.Where(n => n != last)];
        return others.Length == 0 ? last : others[random.Next(others.Length)];
    }
}

/// <summary>
/// Follows the right button and the homing count, one call per game tick.
/// </summary>
/// <remarks>The game watcher feeds it and the menu changes its numbers, so both go through one lock.</remarks>
public sealed class HomingTracker
{
    // Measured in the game with the level 4 hand. The stream starts on the 11th tick, lets out 2 daggers
    // every 3 ticks, and letting go adds 2. Let go before it starts and it is a shotgun of 30.
    private const Int32 CST_WAIT = 10, CST_EXTRA = 2;
    private const Int32 CST_LEAST_BAR = 60, CST_ROOM = 9;
    private const Int32 CST_HISTORY = 7, CST_MARKS = 5, CST_GOOD_TO_HIDE = 6, CST_MISSES_TO_SHOW = 2;

    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<HistoryDot> _history = [];
    private readonly List<BarMark> _marks = [];
    private readonly Queue<Int32> _off = new();
    private HomingNumbers _numbers = HomingNumbers.Parse(HomingNumbers.CST_USUAL)!;
    private Int32 _target, _homing = -1, _before, _held, _streak, _best, _misses;
    private Boolean _holding, _hidden;
    private Double _origin, _askedAt;
    private Result _result;
    private String _word = "", _detail = "";

    public volatile View Current = null!;
    public volatile Boolean Hides;
    public volatile Boolean Blind;     // never shows the bar
    public Action<String>? Log;

    /// <summary>
    /// Starts with the usual numbers.
    /// </summary>
    /// <param name="random">Where the chance comes from.</param>
    public HomingTracker(Random? random = null)
    {
        _random = random ?? new Random();
        Ask(at: 0);
        Say(Result.None, "Hold right click", "Let out this many");
        Publish();
    }

    /// <summary>
    /// How many daggers come out of one hold.
    /// </summary>
    /// <param name="held">How many ticks the button was down.</param>
    /// <returns>The number of daggers, or 0 when the stream never started.</returns>
    public static Int32 Out(Int32 held) => held <= CST_WAIT ? 0 : (2 * (held - CST_WAIT) + 1) / 3 + CST_EXTRA;

    /// <summary>
    /// Counts how long the shot timer still has to run with the button down.
    /// </summary>
    /// <param name="timer">The shot timer.</param>
    /// <returns>The number of ticks until it reaches zero.</returns>
    private static Int32 TicksToFire(Single timer)
    {
        Int32 ticks = 0;
        // A hair below zero is zero. The two can differ by rounding alone.
        while (timer < -Gun.Dt / 4)
        {
            timer = Gun.Advance(timer, held: true);
            ticks++;
        }
        return ticks;
    }

    /// <summary>
    /// When to let go for a number.
    /// </summary>
    /// <param name="number">How many daggers to let out.</param>
    /// <returns>The shortest and longest hold that does it.</returns>
    public static HoldWindow WindowFor(Int32 number)
    {
        Int32 lo = CST_WAIT + 1;
        while (Out(lo) < number)
        {
            lo++;
        }
        Int32 hi = lo;
        while (Out(hi + 1) == number)
        {
            hi++;
        }
        return new HoldWindow(lo, hi);
    }

    /// <summary>
    /// Changes which numbers it asks for.
    /// </summary>
    /// <param name="numbers">The numbers.</param>
    public void Use(HomingNumbers numbers)
    {
        lock (_lock)
        {
            _numbers = numbers;
            _marks.Clear();
            Ask(Game.Now);
            Publish();
        }
    }

    /// <summary>
    /// Redraws after a setting changes.
    /// </summary>
    public void Refresh()
    {
        lock (_lock)
        {
            Publish();
        }
    }

    /// <summary>
    /// Forgets the run before.
    /// </summary>
    public void NewRun()
    {
        lock (_lock)
        {
            _homing = -1;
            _holding = _hidden = false;
            _streak = _misses = 0;
            _history.Clear();
            _marks.Clear();
            _off.Clear();
            Ask(Game.Now);
            Say(Result.None, "Hold right click", "Let out this many");
            Publish();
        }
    }

    /// <summary>
    /// Takes in one game tick.
    /// </summary>
    /// <param name="at">When it happened.</param>
    /// <param name="elapsed">How many ticks passed since the last call. More than 1 when the game ran several in one frame.</param>
    /// <param name="timer">The shot timer, which both buttons share.</param>
    /// <param name="shoot">What the right button did.</param>
    /// <param name="homing">How many homing daggers are left.</param>
    public void Tick(Double at, Int32 elapsed, Single timer, Int32 shoot, Int32 homing)
    {
        lock (_lock)
        {
            if (shoot == Gun.Hold)
            {
                if (!_holding)
                {
                    Start(at, timer, homing);
                    elapsed = 1;
                }
                _held += elapsed;
                // Follow the game's own ticks so the bar stays in step with it.
                _origin += .2 * (at - _held * Gun.TickMs - _origin);
            }
            else if (_holding)
            {
                Finish(_before - homing, at);
            }
            _homing = homing;
            Publish();
        }
    }

    /// <summary>
    /// Notes the start of a hold.
    /// </summary>
    /// <param name="at">When it happened.</param>
    /// <param name="timer">The shot timer after this tick.</param>
    /// <param name="homing">How many homing daggers are left.</param>
    private void Start(Double at, Single timer, Int32 homing)
    {
        _holding = true;
        _before = _homing < 0 ? homing : _homing;
        // Right after a shotgun the stream takes longer to start, so the bar waits for that part.
        Int32 wait = TicksToFire(timer) - TicksToFire(Gun.Advance(Gun.Idle, held: true));
        _held = -wait;
        _origin = at + (wait - 1) * Gun.TickMs;
    }

    /// <summary>
    /// Judges a hold.
    /// </summary>
    /// <param name="count">How many homing daggers it let out.</param>
    /// <param name="at">When it ended.</param>
    private void Finish(Int32 count, Double at)
    {
        _holding = false;
        Int32 held = _held;
        if (held <= CST_WAIT)
        {
            if (count > 0)
            {
                Say(Result.TooEarly, "Shotgun", $"A quick click lets out {count} at once");
            }
            else
            {
                Say(Result.None, "Hold right click", "Let out this many");
            }
            return;
        }

        Int32 off = count - _target;
        String word = "Spot on";
        if (off < 0)
        {
            word = $"{-off} short";
        }
        else if (off > 0)
        {
            word = $"{off} too many";
        }
        // The colors go by how far off it was. Green is exact, yellow is one off and red is worse.
        Boolean close = Math.Abs(off) <= 1;
        Result result = Result.Shotgun;
        if (off != 0)
        {
            result = close ? Result.TooEarly : Result.TooLate;
        }
        _history.Add(new HistoryDot(result, Loose: false));
        if (_history.Count > CST_HISTORY)
        {
            _history.RemoveAt(0);
        }
        _off.Enqueue(Math.Abs(off));
        if (_off.Count > 12)
        {
            _off.Dequeue();
        }
        _streak = close ? _streak + 1 : 0;
        _misses = close ? 0 : _misses + 1;
        _best = Math.Max(_best, _streak);
        _marks.Add(new BarMark(Math.Min(1, (held + .5) / BarTicks), result));
        if (_marks.Count > CST_MARKS)
        {
            _marks.RemoveAt(0);
        }
        Log?.Invoke($"homing asked {_target} got {count} held {held} expected {Out(held)}");

        Boolean was = _hidden;
        Hide();
        String detail = $"You let out {count} for {_target}";
        if (was != _hidden && !Blind)
        {
            detail = _hidden ? "Now without the bar" : "The bar is back";
        }
        Say(result, word, detail);
        Ask(at);
    }

    /// <summary>
    /// Takes the bar away after a good streak and brings it back after misses.
    /// </summary>
    private void Hide()
    {
        if (!Hides || _misses >= CST_MISSES_TO_SHOW)
        {
            _hidden = false;
        }
        else if (_streak >= CST_GOOD_TO_HIDE)
        {
            _hidden = true;
        }
    }

    /// <summary>
    /// Asks for the next number.
    /// </summary>
    /// <param name="at">When, so the panel can light it up.</param>
    private void Ask(Double at)
    {
        Int32 next = _numbers.Next(_target, _random);
        if (next == _target)
        {
            return;
        }
        // Where you let go for another number would only confuse here.
        _marks.Clear();
        _target = next;
        _askedAt = at;
    }

    private void Say(Result result, String word, String detail)
    {
        _result = result;
        _word = word;
        _detail = detail;
    }

    // The same length for every number in the range, so a longer hold always looks longer.
    private Int32 BarTicks => Math.Max(CST_LEAST_BAR, WindowFor(_numbers.Highest).Hi + CST_ROOM);

    /// <summary>
    /// Hands the panel a fresh picture of everything.
    /// </summary>
    private void Publish()
    {
        Double bar = BarTicks;
        HoldWindow exact = WindowFor(_target);
        HoldWindow under = WindowFor(Math.Max(HomingNumbers.CST_FEWEST, _target - 1));
        HoldWindow above = WindowFor(_target + 1);
        Double? off = _off.Count == 0 ? null : _off.Average();
        Result fill = _holding && _held > above.Hi ? Result.TooLate : Result.None;
        Current = new View(_result, _word, _detail, _streak, _best, [.. _history], _holding ? [] : [.. _marks],
            BandFrom: exact.Lo / bar, BandTo: (exact.Hi + 1) / bar, GunFrom: under.Lo / bar, GunTo: (above.Hi + 1) / bar,
            Level: 0, Hidden: Blind || (Hides && _hidden), FillFrom: _holding ? _origin : null, FillAt: null, FillResult: fill)
        {
            BarMs = bar * Gun.TickMs,
            Number = _target,
            NumberAt = _askedAt,
            Off = off,
        };
    }
}
