using System;
using System.Collections.Generic;
using System.Globalization;

namespace DevilDaggersTrainer;

public enum Result { None, Shotgun, TooEarly, TooLate, TooSlow }

// The game's shot timer. Same rules as the practice page, in the same single precision.
public static class Gun
{
    public const double TickMs = 1000 / 60.0;
    public const int Hold = 1, Release = 2;
    public static readonly float Dt = 1f / 60f, Idle = -.15f, PostShot = Dt - 1.4f / 1.8f;

    public static float Advance(float timer, bool held)
    {
        timer = held ? timer + Dt : Math.Min(timer, Idle);
        if (timer < Idle) timer += Dt;
        return Math.Min(0, timer);
    }

    // What one game tick does to the timer.
    public static float Step(float timer, int shoot)
    {
        if (shoot != Release) return Advance(timer, shoot == Hold);
        if (timer >= 0) return 0;
        return timer >= Idle ? PostShot : Advance(timer, false);
    }

    // Letting go after lo to hi held ticks fires a shotgun.
    public static (int Lo, int Hi) WindowFor(float timer)
    {
        int lo = 0, n = 0;
        for (; timer < 0; n++)
        {
            if (timer < Idle) lo++;
            timer = Advance(timer, true);
        }
        return (lo, n - 1);
    }
}

// One of the round dots, and one of the ticks at the bottom of the bar.
public sealed record HistoryDot(Result Result);
public sealed record BarMark(double At, Result Result);

// Everything the panel needs to draw one frame. Never changed after it is published.
public sealed record View(
    Result Result, string Word, string Detail, int Streak, int Best,
    HistoryDot[] History, BarMark[] Marks,
    double BandFrom, double BandTo,       // where to let go
    double GunFrom, double GunTo,         // where the gun really fires a shotgun
    bool Hidden,
    double? FillFrom, double? FillAt, Result FillResult)
{
    public double BarMs { get; init; } = Tracker.BarMs;
    public int Number { get; init; }           // the homing number to match, or 0 for the shotgun
    public double NumberAt { get; init; }      // when it was asked, so it can flash
    public double? Off { get; init; }          // how far off the homing numbers usually are
}

// Turns the game's ticks into results. One call per game tick, in order.
public sealed class Tracker
{
    public const double BarMs = 600;          // the bar covers 0.6 s, like the page
    private const int MaxGapTicks = 9;        // 0.15 s with the button up ends a chain
    private const int ResetTicks = 180;       // 3 s after a chain ends
    private static readonly (int Lo, int Hi) FollowUp = AfterShot();

    private readonly List<HistoryDot> _history = [];
    private readonly List<BarMark> _marks = [];
    private float _timer = Gun.Idle;
    private int _last, _held, _up, _streak, _best;
    private bool _holding, _chain, _onBar, _ended, _rapid;
    private double _origin;
    private (int Lo, int Hi) _window = FollowUp, _band = FollowUp;
    private Result _result;
    private string _word = "", _detail = "";
    private double? _frozen;

    public volatile View Current = null!;
    public volatile bool Blind;        // never shows the bar
    public volatile bool InFight;      // in a run with enemies, where holding on is rapid fire and not a late shotgun
    public Action<string>? Log;
    public int Misreads { get; private set; }
    public event Action<Result, int, int, int>? Judged;

    public Tracker() => Fresh();

    private static (int, int) AfterShot()
    {
        float timer = Gun.PostShot;
        for (int i = 1; i < 3; i++) timer = Gun.Advance(timer, false);
        return Gun.WindowFor(timer);
    }

    public void NewRun()
    {
        _timer = Gun.Idle;
        _last = _held = _up = 0;
        _streak = 0;
        _history.Clear();
        Fresh();
    }

    // Redraws after a setting changes.
    public void Refresh() => Publish();

    private void Fresh()
    {
        _holding = _chain = _onBar = _ended = _rapid = false;
        _band = FollowUp;
        _frozen = null;
        _marks.Clear();
        Say(Result.None, "Click, then hold", Blind ? "Let go by feel" : "Release in the gold zone");
        Publish();
    }

    // elapsed is how many game ticks passed since the last call. It is 1 unless the game
    // ran several ticks in one frame. Then the ones in between are worked out from the timer.
    public void Tick(double at, int elapsed, float timer, int shoot)
    {
        if (elapsed > 1)
        {
            foreach (int s in Between(Math.Min(elapsed, 5) - 1, timer, shoot))
                Step(at - --elapsed * Gun.TickMs, Gun.Step(_timer, s), s);
        }
        Step(at, timer, shoot);
        Publish();
    }

    private int[] Between(int count, float end, int shoot)
    {
        end = Math.Min(0, end);
        int[] best = new int[count];
        Array.Fill(best, _last == Gun.Hold ? Gun.Hold : 0);
        int fewest = int.MaxValue, total = (int)Math.Pow(3, count);
        for (int code = 0; code < total; code++)
        {
            int[] tries = new int[count];
            for (int i = 0, c = code; i < count; i++, c /= 3) tries[i] = c % 3;
            float timer = _timer;
            int previous = _last, changes = 0;
            bool possible = true;
            for (int i = 0; i <= count && possible; i++)
            {
                int s = i < count ? tries[i] : shoot;
                possible = !(previous == Gun.Hold && s == 0);
                // Letting go without a hold before it is a click shorter than a tick, so prefer anything else.
                if (s == Gun.Release && previous != Gun.Hold) changes += 4;
                else if (s != previous) changes++;
                timer = Gun.Step(timer, s);
                previous = s;
            }
            if (!possible || changes >= fewest || Math.Abs(timer - end) > .002f) continue;
            fewest = changes;
            best = tries;
        }
        return best;
    }

    private void Step(double at, float timer, int shoot)
    {
        float before = _timer;
        if (shoot == Gun.Hold)
        {
            if (!_holding) Start(at, before);
            _held++;
            // Follow the game's own ticks so the bar stays in step with it.
            _origin += .2 * (at - _held * Gun.TickMs - _origin);
            if (InFight && !_rapid && _held > _window.Hi && (!_onBar || _held * Gun.TickMs >= BarMs)) RapidFire();
        }
        else if (shoot == Gun.Release)
        {
            if (!_holding) Start(at, before);
            if (_rapid)
            {
                Fresh();
                _up = 0;
            }
            else Finish(before, timer);
        }
        else
        {
            if (_holding) Fresh();
            _up++;
            if (_chain && _up > MaxGapTicks) TooSlow();
            else if (_ended && _up > ResetTicks) Fresh();
        }
        _timer = Math.Min(0, timer);
        _last = shoot;
    }

    private void Start(double at, float before)
    {
        if (_chain && _up > MaxGapTicks) TooSlow();
        _holding = true;
        _held = 0;
        _origin = at - Gun.TickMs;
        _window = Gun.WindowFor(before);
        _onBar = _chain;
        _band = _onBar ? _window : FollowUp;
        _frozen = null;
    }

    private void Finish(float before, float after)
    {
        (int lo, int hi) = _window;
        // The game's own timer decides. It drops far below zero only when a shotgun fires.
        Result result = before >= 0 ? Result.TooLate
            : before >= Gun.Idle && after < -.6f ? Result.Shotgun
            : Result.TooEarly;
        Result expected = _held > hi ? Result.TooLate : _held >= lo ? Result.Shotgun : Result.TooEarly;
        if (result != expected) Misreads++;
        bool opener = !_onBar;
        double place = Math.Min(1, (_held + .5) * Gun.TickMs / BarMs);
        _frozen = _onBar || result == Result.TooLate ? place : null;
        _holding = false;
        _chain = result == Result.Shotgun;
        _ended = !_chain;
        if (_onBar)
        {
            _marks.Add(new BarMark(place, result));
            if (_marks.Count > 5) _marks.RemoveAt(0);
        }
        Record(result);
        switch (result)
        {
            case Result.Shotgun when opener:
                Say(result, "Opening shot", Blind ? "Now hold and let go by feel" : "Release in the gold zone");
                break;
            case Result.Shotgun:
                Say(result, "Shotgun", Blind ? Milliseconds(_held - lo) + " after it was ready" : "");
                break;
            case Result.TooEarly:
                Say(result, "Too early", opener ? "The cooldown was still going" : Milliseconds(lo - _held) + " early");
                break;
            default:
                Say(result, "Too late", Milliseconds(_held - hi) + " late");
                break;
        }
        Log?.Invoke($"{result,-9} {(opener ? "opening" : "chain"),-7} up {_up,3} held {_held,3} window {lo}-{hi} timer {before:0.0000} to {after:0.0000} began {_origin:0.00}{(result == expected ? "" : "  MODEL SAID " + expected)}");
        Judged?.Invoke(result, _held, lo, hi);
        _up = 0;
    }

    // Only a hold in a streak can be a late shotgun, and only until it runs off the end of the bar.
    // Rapid fire ends the streak but isn't a miss.
    private void RapidFire()
    {
        _rapid = true;
        _chain = false;
        _streak = 0;
        _marks.Clear();
        Say(Result.None, "Rapid fire", "");
    }

    private void TooSlow()
    {
        _chain = false;
        _ended = true;
        Record(Result.TooSlow);
        Say(Result.TooSlow, "Too slow", "Click again right away");
    }

    private void Record(Result result)
    {
        _streak = result == Result.Shotgun ? _streak + 1 : 0;
        _best = Math.Max(_best, _streak);
        _history.Add(new HistoryDot(result));
        if (_history.Count > 12) _history.RemoveAt(0);
    }

    private void Say(Result result, string word, string detail) => (_result, _word, _detail) = (result, word, detail);

    private static string Milliseconds(int ticks) => Math.Round(ticks * Gun.TickMs).ToString(CultureInfo.InvariantCulture) + " ms";

    private void Publish()
    {
        bool over = _holding && !_rapid && _held > _window.Hi;
        double from = _band.Lo * Gun.TickMs / BarMs, to = Math.Min(1, (_band.Hi + 1) * Gun.TickMs / BarMs);
        // Says so right when the target has passed. How late it was comes when the button is let go.
        (string word, string detail) = over ? ("Too late", _onBar ? "Let go now" : "The first click is a quick click") : (_word, _detail);
        Current = new View(over ? Result.TooLate : _result, word, detail, _streak, _best, [.. _history], [.. _marks],
            BandFrom: from, BandTo: to, GunFrom: from, GunTo: to, Hidden: Blind,
            _holding && !_rapid && (_onBar || over) ? _origin : null, _frozen,
            over ? Result.TooLate : _holding ? Result.None : _result);
    }
}
