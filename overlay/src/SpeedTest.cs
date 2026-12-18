// Finds your best look speed. While you play in its arena it changes the speed every round without
// saying what it is. The replay of the run then tells how well each round went.
//
//   run time   0      10     20              50     60              90
//              |------|------|---------------|------|---------------|---
//              start  round 1, getting used  | round 2 gets a new speed
//                     to it   counts         |        counts
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// The scored part of one round, with what decides whether it counts.
/// </summary>
public sealed record RoundReading(Round Round, Double Squids, Int32 Shots);

/// <summary>
/// The blind look speed test, from handing out speeds to reading the result.
/// </summary>
/// <remarks>The game watcher, the replay reader and the menu all call it, so everything goes through one lock.</remarks>
public sealed class SpeedTest
{
    public const String CST_ARENA = "sensitivity";
    public const Int32 CST_FULL_TEST = 9, CST_MORE = 4;
    private const Int32 CST_LEAD_IN = 10, CST_ROUND = 40, CST_SETTLE = 10;
    private const Int32 CST_FEWEST_TO_FIT = 5, CST_FEWEST_SHOTS = 300;
    private const Double CST_FEWEST_SQUIDS = 4.5;         // out of six, and one that dies is only gone for a second or two
    private static readonly String CST_FILE = Path.Combine(AppContext.BaseDirectory, "sensitivity.json");

    /// <summary>
    /// Everything that has to survive the overlay closing.
    /// </summary>
    public sealed class State
    {
        public Double Start { get; set; }                       // your own speed when the test began
        public Int32 Goal { get; set; } = CST_FULL_TEST;
        public List<Round> Rounds { get; set; } = [];
        public List<Double> Upcoming { get; set; } = [];
        public String ArenaBefore { get; set; } = "normal";
        // Your own speed and every speed the game was given since. A crash in the middle of a round
        // leaves one of those in the game, and this is how the next start can tell.
        public Single? Own { get; set; }
        public List<Single> Lent { get; set; } = [];
    }

    private sealed record Played(Double[] Speeds, Boolean[] Kept, Single Ended);

    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Played> _waiting = [];      // runs that ended and whose replay hasn't been read yet
    private readonly State _state;
    private List<Double> _speeds = [];                // what this run is using, round by round
    private List<Boolean> _kept = [];                 // whether the game really used that speed all the way
    private Boolean _running, _blocked, _stopped;
    private Int32 _round = -1;
    private Single _time;
    private Double _nextLook;
    private Int32 _thrownAway;                        // rounds lost because the run before was restarted

    public Action<String>? Log;

    /// <summary>
    /// Picks up where the last session left off.
    /// </summary>
    /// <param name="random">Where the chance comes from.</param>
    /// <param name="log">Where to write what happens.</param>
    public SpeedTest(Random? random = null, Action<String>? log = null)
    {
        _random = random ?? new Random();
        Log = log;
        _state = Load();
    }

    public Single? SavedBaseline()
    {
        lock (_lock)
        {
            Single? saved = LookSpeed.Saved;
            return saved == null || _state.Lent.Contains(saved.Value) ? _state.Own : saved;
        }
    }

    private Boolean Started => _state.Start > 0;

    public Int32 Done { get { lock (_lock) { return Math.Min(_state.Rounds.Count, _state.Goal); } } }
    public Int32 Goal { get { lock (_lock) { return _state.Goal; } } }
    public Boolean Finished { get { lock (_lock) { return Started && _state.Rounds.Count >= _state.Goal; } } }
    public String ArenaBefore { get { lock (_lock) { return _state.ArenaBefore; } } }

    /// <summary>
    /// Reads the saved test.
    /// </summary>
    /// <returns>The saved test, or an empty one.</returns>
    private State Load()
    {
        if (!File.Exists(CST_FILE))
        {
            return new State();
        }
        try
        {
            String text = File.ReadAllText(CST_FILE);
            return JsonSerializer.Deserialize<State>(text) ?? new State();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log?.Invoke("could not read the saved sensitivity test. " + e.Message);
            return new State();
        }
    }

    /// <summary>
    /// Saves the test. The old file stays whole until the new one is.
    /// </summary>
    private void Save()
    {
        String text = JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true });
        try
        {
            File.WriteAllText(CST_FILE + ".new", text);
            File.Move(CST_FILE + ".new", CST_FILE, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke("could not save the sensitivity test. " + e.Message);
        }
    }

    /// <summary>
    /// Starts a new test, carries on with the one under way, or adds rounds to a finished one.
    /// </summary>
    /// <param name="arenaNow">The arena to go back to afterwards.</param>
    /// <param name="over">Whether to throw away the rounds so far.</param>
    /// <returns>False when there is no telling what your own speed is.</returns>
    public Boolean Begin(String arenaNow, Boolean over = false)
    {
        lock (_lock)
        {
            if (over || !Started)
            {
                Single? own = SavedBaseline();
                if (own == null)
                {
                    Log?.Invoke("could not start the sensitivity test because your look speed can't be read");
                    return false;
                }
                _state.Start = own.Value;
                _state.Goal = CST_FULL_TEST;
                _state.Rounds = [];
                _state.Upcoming = [];
            }
            else if (_state.Rounds.Count >= _state.Goal)
            {
                _state.Goal = _state.Rounds.Count + CST_MORE;
            }
            if (arenaNow != CST_ARENA)
            {
                _state.ArenaBefore = arenaNow;
            }
            Save();
            Log?.Invoke($"sensitivity test ready, {_state.Rounds.Count} of {_state.Goal} rounds done");
            return true;
        }
    }

    /// <summary>
    /// Works out the best speed so far.
    /// </summary>
    /// <returns>The estimate, or null when there are too few rounds.</returns>
    public Estimate? Best()
    {
        lock (_lock)
        {
            return _state.Rounds.Count < CST_FEWEST_TO_FIT ? null : Aim.Fit(_state.Rounds, _state.Start);
        }
    }

    /// <summary>
    /// Keeps the game on the right speed. Called many times a second during a run in the arena.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    /// <param name="time">How long the run has lasted, in seconds.</param>
    /// <returns>Something to show right now, or null.</returns>
    public String? Play(LookSpeed game, Single time)
    {
        lock (_lock)
        {
            if (!Started || _stopped)
            {
                return null;
            }
            if (!_running || time < _time)
            {
                StartRun(game);
            }
            _time = time;
            if (_blocked)
            {
                return time < 5 ? "The overlay can't find your look speed, so this run won't count." : null;
            }

            Int32 round = Math.Max(0, (Int32)Math.Floor((time - CST_LEAD_IN) / CST_ROUND));
            Double into = time - CST_LEAD_IN - round * CST_ROUND;
            Boolean over = _state.Rounds.Count + round >= _state.Goal;
            if (round != _round)
            {
                StartRound(game, round, over, into);
            }
            if (over)
            {
                return into < 8 ? "That's every round. Your own speed is back. End the run to see how it went." : null;
            }

            // Anything else changing the speed spoils the round.
            Single? now = game.Now;
            if (now != (Single)_speeds[round])
            {
                _kept[round] = false;
            }
            if (round == 0 && _thrownAway > 0)
            {
                return time < 5 ? $"Restarting threw away {Rounds(_thrownAway)}. Let a run end by itself to keep them." : null;
            }
            if (round == 0)
            {
                return time < 3 ? "Leave the Squids alone and kill every skull." : null;
            }
            return into < 2 ? "New speed" : null;
        }
    }

    /// <summary>
    /// Gets ready for a run and notes the speed to give back after it.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    private void StartRun(LookSpeed game)
    {
        // Restarting in the middle of a run leaves no replay, so there is nothing to score.
        _thrownAway = _running ? _kept.Take(_round).Count(k => k) : 0;
        if (_running)
        {
            GiveBack(game);
            Log?.Invoke($"the run was restarted, which threw away {_thrownAway} finished rounds");
        }
        Single? now = game.Now;
        // A speed the test never set is one you picked yourself.
        if (now != null && (_state.Own == null || !_state.Lent.Contains(now.Value)))
        {
            _state.Own = now;
        }
        // The first run of a test settles where it starts from.
        if (_state.Own != null && _state.Rounds.Count == 0 && _state.Upcoming.Count == 0)
        {
            _state.Start = _state.Own.Value;
        }
        _running = true;
        _blocked = now == null;
        _round = -1;
        _speeds = [.. _state.Upcoming];
        _kept = [];
        if (_blocked)
        {
            Log?.Invoke("this run doesn't count for the sensitivity test because the look speed wasn't found");
        }
    }

    /// <summary>
    /// Gives the game the speed of a new round, or your own one when every round is done.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    /// <param name="round">Which round of this run it is, from 0.</param>
    /// <param name="over">Whether every round of the test has been played.</param>
    /// <param name="into">How many seconds ago the round began.</param>
    private void StartRound(LookSpeed game, Int32 round, Boolean over, Double into)
    {
        _round = round;
        while (_kept.Count <= round)
        {
            _kept.Add(false);
        }
        if (over)
        {
            GiveBack(game);
            return;
        }
        while (_speeds.Count <= round)
        {
            Double best = _state.Rounds.Count < CST_FEWEST_TO_FIT ? _state.Start : Aim.Fit(_state.Rounds, _state.Start).Best;
            Double last = _state.Rounds.Count > 0 ? _state.Rounds[^1].Speed : _state.Start;
            if (_speeds.Count > 0)
            {
                last = _speeds[^1];
            }
            _speeds.AddRange(Aim.Next(_state.Rounds.Count + _speeds.Count, best, _state.Start, last, _random));
        }
        // Written down before the game gets it, so there is no moment a crash could hide it.
        _state.Upcoming = [.. _speeds];
        _state.Lent.Add((Single)_speeds[round]);
        Save();
        game.Now = (Single)_speeds[round];
        // Starting late means the overlay missed part of the round.
        _kept[round] = into < 2;
        Log?.Invoke($"sensitivity round {_state.Rounds.Count + round + 1} started");
    }

    /// <summary>
    /// Makes sure the game has your own speed. Called all the time when no test run is going.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    public void Rest(LookSpeed game)
    {
        lock (_lock)
        {
            if (_running)
            {
                EndRun(game);
                return;
            }
            if (_state.Lent.Count == 0 || Game.Now < _nextLook)
            {
                return;
            }
            _nextLook = Game.Now + 1000;
            GiveBack(game);
        }
    }

    /// <summary>
    /// Gives your speed back for good, because the overlay is closing.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    public void Stop(LookSpeed game)
    {
        lock (_lock)
        {
            _stopped = true;
            if (_running)
            {
                EndRun(game);
            }
        }
    }

    /// <summary>
    /// Ends a run and remembers it until its replay turns up.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    private void EndRun(LookSpeed game)
    {
        _running = false;
        _round = -1;
        if (!_blocked)
        {
            _waiting.Add(new Played([.. _speeds], [.. _kept], _time));
        }
        if (_waiting.Count > 5)
        {
            _waiting.RemoveAt(0);
        }
        GiveBack(game);
    }

    /// <summary>
    /// Puts your own speed back if the game has one from the test.
    /// </summary>
    /// <param name="game">The look speed of the game.</param>
    private void GiveBack(LookSpeed game)
    {
        Single? now = game.Now;
        if (_state.Own == null || now == null || now == _state.Own || !_state.Lent.Contains(now.Value))
        {
            return;
        }
        game.Now = _state.Own;
        now = game.Now;
        Log?.Invoke(now == _state.Own ? "your own look speed is back" : "could not put your look speed back, trying again");
    }

    /// <summary>
    /// Checks the game's settings file after the game has closed, in case it saved a speed from the test.
    /// </summary>
    public void Mend()
    {
        lock (_lock)
        {
            _running = false;
            if (_state.Lent.Count == 0 || _state.Own == null)
            {
                return;
            }
            Single? saved = LookSpeed.Saved;
            if (saved == null)
            {
                return;
            }
            if (saved != _state.Own && _state.Lent.Contains(saved.Value))
            {
                Boolean mended = LookSpeed.Save(_state.Own.Value);
                if (!mended)
                {
                    return;
                }
                Log?.Invoke("put your own look speed back in the game's settings file");
            }
            _state.Lent.Clear();
            Save();
        }
    }

    /// <summary>
    /// Makes a speed your own, in the running game and in its settings file.
    /// </summary>
    /// <param name="game">The look speed of the game, or null when it isn't running.</param>
    /// <param name="speed">The speed to use from now on.</param>
    /// <returns>Whether it worked.</returns>
    public Boolean Use(LookSpeed? game, Single speed)
    {
        lock (_lock)
        {
            if (_running)
            {
                Log?.Invoke("did not set the look speed because a test run is going");
                return false;
            }
            if (game != null)
            {
                game.Now = speed;
                Single? now = game.Now;
                if (now != speed)
                {
                    Log?.Invoke("could not set the look speed in the game");
                    return false;
                }
            }
            Boolean saved = LookSpeed.Save(speed);
            if (!saved)
            {
                return false;
            }
            _state.Own = speed;
            Save();
            Log?.Invoke("your own look speed was changed");
            return true;
        }
    }

    /// <summary>
    /// Reads the rounds out of a finished run.
    /// </summary>
    /// <param name="run">The replay of the run.</param>
    /// <returns>What to tell you about it, or null when the run wasn't part of the test.</returns>
    public Card? Take(Replay run)
    {
        lock (_lock)
        {
            Int32 which = _waiting.FindLastIndex(w => Math.Abs(w.Ended - run.Time) < .25f);
            if (which < 0)
            {
                return null;
            }
            Played played = _waiting[which];
            _waiting.RemoveAt(which);

            Int32 got = 0, fewSquids = 0, fewShots = 0;
            for (Int32 i = 0; i < played.Kept.Length && i < played.Speeds.Length && _state.Rounds.Count < _state.Goal; i++)
            {
                Int32 from = CST_LEAD_IN + i * CST_ROUND + CST_SETTLE, to = CST_LEAD_IN + (i + 1) * CST_ROUND;
                if (!played.Kept[i] || run.Ticks.Count < to * 60)
                {
                    continue;
                }
                RoundReading reading = Read(run, from: from * 60, to: to * 60, played.Speeds[i]);
                if (reading.Squids < CST_FEWEST_SQUIDS)
                {
                    fewSquids++;
                    continue;
                }
                if (reading.Shots < CST_FEWEST_SHOTS)
                {
                    fewShots++;
                    continue;
                }
                _state.Rounds.Add(reading.Round);
                _state.Upcoming.Remove(played.Speeds[i]);
                got++;
            }
            Save();
            Int32 left = _state.Goal - _state.Rounds.Count;
            Log?.Invoke($"sensitivity test read a {run.Time:0.0} second run. {got} rounds counted, {fewSquids} had too few Squids, {fewShots} had too little shooting, {left} to go");
            return left > 0 ? Progress(got, fewSquids, fewShots) : Result();
        }
    }

    /// <summary>
    /// Says how far along the test is after a run.
    /// </summary>
    /// <param name="got">How many rounds of the run counted.</param>
    /// <param name="fewSquids">How many didn't because there were too few Squids.</param>
    /// <param name="fewShots">How many didn't because of too little shooting.</param>
    /// <returns>The card to show.</returns>
    private Card Progress(Int32 got, Int32 fewSquids, Int32 fewShots)
    {
        String why = "";
        if (fewSquids > 0)
        {
            why = $" {Rounds(fewSquids)} didn't count because too few Squids were up.";
        }
        else if (fewShots > 0)
        {
            why = $" {Rounds(fewShots)} didn't count because you weren't shooting much.";
        }
        else if (got == 0)
        {
            why = " The first round ends at 50 seconds and the others take 40 each.";
        }
        return new Card($"{_state.Rounds.Count} of {_state.Goal} rounds done", $"Start another run to carry on. Leave the Squids alone and kill every skull.{why}");
    }

    private static String Rounds(Int32 count) => count == 1 ? "1 round" : $"{count} rounds";

    /// <summary>
    /// Says what the test found.
    /// </summary>
    /// <returns>The card to show, or null when there are too few rounds.</returns>
    public Card? Result()
    {
        Estimate? best = Best();
        if (best == null)
        {
            return null;
        }
        String range = $"{best.Low:0.000} to {best.High:0.000}";
        if (!best.Clear)
        {
            return new Card("No speed clearly won", $"The best could still be anywhere from {range}. Open the coach to see the curve, or do more rounds from the icon by the clock.");
        }
        return new Card($"Your best speed is about {best.Best:0.000}", $"It's most likely somewhere from {range}. Click the icon by the clock to set it in the game, or open the coach to see the curve.");
    }

    /// <summary>
    /// Counts what happened in a part of a run.
    /// </summary>
    /// <param name="run">The replay.</param>
    /// <param name="from">The first tick.</param>
    /// <param name="to">The tick after the last one.</param>
    /// <param name="speed">The look speed that was used.</param>
    /// <returns>The round, how many Squids were alive on average and how many daggers were fired.</returns>
    public static RoundReading Read(Replay run, Int32 from, Int32 to, Double speed)
    {
        List<Enemy> skulls = [.. run.Enemies.Where(e => e.IsSkull && e.Kind != Kind.Spiderling)];
        Int32 length = to - from;
        Int32[] alive = new Int32[length];
        foreach (Enemy skull in skulls)
        {
            Int32 last = Math.Min(to, skull.KilledAt ?? skull.Until);
            for (Int32 t = Math.Max(from, skull.From); t < last; t++)
            {
                alive[t - from]++;
            }
        }

        Double[] time = new Double[Round.CST_CROWDS], kills = new Double[Round.CST_CROWDS], fired = new Double[Round.CST_CROWDS], hits = new Double[Round.CST_CROWDS];
        foreach (Int32 count in alive)
        {
            time[Round.Crowd(count)] += 1 / 60.0;
        }
        foreach (Enemy skull in skulls.Where(s => s.KilledAt > from && s.KilledAt < to))
        {
            // The skull itself was still there the moment before it died.
            Int32 before = skull.KilledAt!.Value - 1 - from;
            kills[Round.Crowd(alive[before])]++;
        }
        foreach (Dagger dagger in run.Daggers.Where(d => !d.Homing && !d.Shotgun && d.Tick >= from && d.Tick < to))
        {
            Int32 crowd = Round.Crowd(alive[dagger.Tick - from]);
            fired[crowd]++;
            if (dagger.Target > 0)
            {
                hits[crowd]++;
            }
        }
        Double squidTicks = run.Enemies.Where(e => e.IsSquid).Sum(e => Math.Max(0, Math.Min(to, e.KilledAt ?? e.Until) - Math.Max(from, e.From)));
        return new RoundReading(new Round(speed, time, kills, fired, hits), squidTicks / length, (Int32)fired.Sum());
    }

    /// <summary>
    /// Gives the coach page what it shows. The speeds stay out of it until the test is over.
    /// </summary>
    /// <returns>Something to write as JSON, or null when no test was ever started.</returns>
    public Object? ForPage()
    {
        lock (_lock)
        {
            if (!Started)
            {
                return null;
            }
            if (_state.Rounds.Count < _state.Goal)
            {
                return new { done = _state.Rounds.Count, goal = _state.Goal };
            }
            Estimate best = Aim.Fit(_state.Rounds, _state.Start);
            return new
            {
                done = _state.Rounds.Count,
                goal = _state.Goal,
                start = _state.Start,
                best = best.Best,
                low = best.Low,
                high = best.High,
                clear = best.Clear,
                curve = best.Curve.Select(c => new[] { Math.Round(c[0], 4), Math.Round(c[1], 4) }),
                rounds = _state.Rounds.Select((r, i) => new[] { Math.Round(r.Speed, 4), Math.Round(best.Scores[i], 4) }),
            };
        }
    }
}
