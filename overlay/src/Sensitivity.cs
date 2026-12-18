// The maths of the sensitivity test. It scores each round against the others, works out which
// look speed is most likely the best one, and picks the speeds to try next.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DevilDaggersTrainer;

/// <summary>
/// What happened in the scored part of one round, split by how many skulls were alive at the time.
/// </summary>
/// <remarks>Crowds are easier to hit, so rounds are only compared like for like.</remarks>
public sealed class Round
{
    public const Int32 CST_CROWDS = 9;

    public Double Speed { get; }
    public Double[] Time { get; }
    public Double[] Kills { get; }
    public Double[] Fired { get; }
    public Double[] Hits { get; }

    /// <summary>
    /// Holds one round. Every array has an entry for each crowd size.
    /// </summary>
    /// <param name="speed">The look speed that was used.</param>
    /// <param name="time">Seconds spent with each crowd.</param>
    /// <param name="kills">Skulls killed.</param>
    /// <param name="fired">Rapid fire daggers fired.</param>
    /// <param name="hits">Rapid fire daggers that hit something.</param>
    public Round(Double speed, Double[] time, Double[] kills, Double[] fired, Double[] hits)
    {
        Speed = speed;
        Time = time;
        Kills = kills;
        Fired = fired;
        Hits = hits;
    }

    /// <summary>
    /// Sorts a number of skulls into one of the crowd sizes.
    /// </summary>
    /// <param name="skulls">How many skulls are alive.</param>
    /// <returns>The place of that crowd in the arrays.</returns>
    public static Int32 Crowd(Int32 skulls) => skulls switch { <= 2 => skulls, <= 4 => 3, <= 7 => 4, <= 12 => 5, <= 19 => 6, <= 29 => 7, _ => 8 };
}

/// <summary>
/// The best look speed so far and how sure that is. A curve point is a speed and how much worse it is than the best, as a log.
/// </summary>
public sealed record Estimate(Double Best, Double Low, Double High, Double[] Scores, Double[][] Curve)
{
    // When almost any speed could still be the best one, naming one would be a guess.
    public Boolean Clear => High < Low * 2.8;
}

/// <summary>
/// Works out which look speed you aim best with from a set of rounds.
/// </summary>
public static class Aim
{
    // Kills a second and hit rate for each crowd size, from top 100 and everyday leaderboard runs.
    // Only a starting point. Your own rounds take over quickly.
    private static readonly Double[] CST_USUAL_KILLS = [.02, .8, 1.1, 1.4, 2.4, 2.8, 4.1, 4.6, 7.5];
    private static readonly Double[] CST_USUAL_HITS = [.05, .17, .25, .27, .28, .3, .32, .36, .5];

    // Speeds are compared in doublings. These are how far to either side the best one is looked for,
    // and how much worse aim could get one doubling away from it.
    private const Double CST_WIDEST = 2.2, CST_STEP = .05;
    private static readonly Double[] CST_DROPS = [.004, .008, .016, .03, .045, .065, .09, .13, .18, .25, .35, .5];

    private static readonly Double[] CST_FIRST_STEPS = [-1.3, -.65, 0, .65, 1.3], CST_LATER_STEPS = [-1.1, -.5, .5, 1.1];
    private const Double CST_SLOWEST = .04, CST_FASTEST = .8;

    /// <summary>
    /// Says how each round went next to the others, as a log. 0.1 is about ten percent better.
    /// </summary>
    /// <param name="rounds">The rounds to compare.</param>
    /// <returns>One score for each round, zero on average.</returns>
    public static Double[] Scores(IReadOnlyList<Round> rounds)
    {
        Double[] kills = Compare(rounds, r => r.Kills, r => r.Time, CST_USUAL_KILLS, weight: 20);
        Double[] hits = Compare(rounds, r => r.Hits, r => r.Fired, CST_USUAL_HITS, weight: 400);
        // Reward keeping the arena clear as well as killing efficiently at a given crowd size.
        // Use the saved time histogram so older rounds are scored on the same basis.
        Double[] pressure = [.. rounds.Select(r => r.Time.Select((seconds, band) => seconds * band).Sum()
            / Math.Max(1, r.Time.Sum()))];
        Double mean = pressure.Average();
        // One fewer crowd band throughout a round is worth about 5% on the log scale.
        return [.. rounds.Select((_, i) => (kills[i] + hits[i]) / 2 + .05 * (mean - pressure[i]))];
    }

    /// <summary>
    /// Splits what was counted into how good the round was and how easy the crowd was.
    /// </summary>
    /// <param name="rounds">The rounds to compare.</param>
    /// <param name="count">What went right, by crowd.</param>
    /// <param name="chances">How much time or how many shots there were for it, by crowd.</param>
    /// <param name="usual">The usual rate for each crowd.</param>
    /// <param name="weight">How many chances the usual rate is worth.</param>
    /// <returns>The log of how good each round was.</returns>
    private static Double[] Compare(IReadOnlyList<Round> rounds, Func<Round, Double[]> count, Func<Round, Double[]> chances, Double[] usual, Double weight)
    {
        Double[] crowd = [.. usual];
        Double[] round = [.. rounds.Select(_ => 1.0)];
        // Going back and forth between the two settles on both.
        for (Int32 pass = 0; pass < 60; pass++)
        {
            for (Int32 i = 0; i < round.Length; i++)
            {
                Double expected = chances(rounds[i]).Zip(crowd, (c, rate) => c * rate).Sum();
                round[i] = (count(rounds[i]).Sum() + 1) / (expected + 1);
            }
            Double middle = Math.Exp(round.Average(Math.Log));
            for (Int32 c = 0; c < crowd.Length; c++)
            {
                Double got = rounds.Sum(r => count(r)[c]);
                Double had = rounds.Select((r, i) => chances(r)[c] * round[i] / middle).Sum();
                crowd[c] = (got + usual[c] * weight) / (had + weight);
            }
        }
        Double average = round.Average(Math.Log);
        return [.. round.Select(r => Math.Log(r) - average)];
    }

    /// <summary>
    /// Estimates the best speed from whole rounds.
    /// </summary>
    /// <param name="rounds">The rounds, in the order they were played.</param>
    /// <param name="start">The speed you came with.</param>
    /// <returns>The estimate.</returns>
    public static Estimate Fit(IReadOnlyList<Round> rounds, Double start)
    {
        Double[] scores = Scores(rounds);
        Double[] steps = [.. rounds.Select(r => Math.Log2(r.Speed / start))];
        return Fit(steps, scores, start);
    }

    /// <summary>
    /// Tries every best speed and every steepness, and weighs each by how well it explains the scores.
    /// </summary>
    /// <param name="steps">How many doublings each round's speed was from the start.</param>
    /// <param name="scores">How each round went, as a log.</param>
    /// <param name="start">The speed you came with.</param>
    /// <returns>The estimate.</returns>
    public static Estimate Fit(Double[] steps, Double[] scores, Double start)
    {
        Int32 places = (Int32)Math.Round(2 * CST_WIDEST / CST_STEP) + 1;
        Double[] peak = [.. Enumerable.Range(0, places).Select(i => -CST_WIDEST + i * CST_STEP)];
        Double[,] chance = new Double[places, CST_DROPS.Length];
        Double top = Double.NegativeInfinity;
        for (Int32 p = 0; p < places; p++)
        {
            // Without any evidence, the best is somewhere around the speed you came with.
            Double before = -.5 * Math.Pow(peak[p] / 1.1, 2);
            for (Int32 d = 0; d < CST_DROPS.Length; d++)
            {
                chance[p, d] = before + Likelihood(steps, scores, peak: peak[p], drop: CST_DROPS[d]);
                top = Math.Max(top, chance[p, d]);
            }
        }

        Double total = 0;
        for (Int32 p = 0; p < places; p++)
        {
            for (Int32 d = 0; d < CST_DROPS.Length; d++)
            {
                chance[p, d] = Math.Exp(chance[p, d] - top);
                total += chance[p, d];
            }
        }

        Double[] here = new Double[places];
        Double mean = 0;
        for (Int32 p = 0; p < places; p++)
        {
            for (Int32 d = 0; d < CST_DROPS.Length; d++)
            {
                chance[p, d] /= total;
                here[p] += chance[p, d];
            }
            mean += peak[p] * here[p];
        }

        // How much worse each speed is expected to be than the best, over everything that could still be true.
        Double[][] curve = new Double[places][];
        for (Int32 i = 0; i < places; i++)
        {
            Double loss = 0;
            for (Int32 p = 0; p < places; p++)
            {
                for (Int32 d = 0; d < CST_DROPS.Length; d++)
                {
                    loss += chance[p, d] * CST_DROPS[d] * Math.Pow(peak[i] - peak[p], 2);
                }
            }
            curve[i] = [start * Math.Pow(2, peak[i]), -loss];
        }
        Double low = start * Math.Pow(2, peak[Reaches(here, share: .1)]);
        Double high = start * Math.Pow(2, peak[Reaches(here, share: .9)]);
        return new Estimate(start * Math.Pow(2, mean), low, high, scores, curve);
    }

    /// <summary>
    /// Finds where a list of chances has added up to a share of the whole.
    /// </summary>
    /// <param name="chances">The chances, adding up to 1.</param>
    /// <param name="share">The share to reach.</param>
    /// <returns>The place in the list.</returns>
    private static Int32 Reaches(Double[] chances, Double share)
    {
        Double sum = 0;
        for (Int32 i = 0; i < chances.Length; i++)
        {
            sum += chances[i];
            if (sum >= share)
            {
                return i;
            }
        }
        return chances.Length - 1;
    }

    /// <summary>
    /// Says how likely the scores are if the best speed is here and aim falls off this fast.
    /// </summary>
    /// <param name="steps">How many doublings each round's speed was from the start.</param>
    /// <param name="scores">How each round went, as a log.</param>
    /// <param name="peak">Where the best speed would be.</param>
    /// <param name="drop">How much worse aim would get one doubling away from it.</param>
    /// <returns>The log of the likelihood.</returns>
    private static Double Likelihood(Double[] steps, Double[] scores, Double peak, Double drop)
    {
        // Nobody knows your level, how much you warm up or tire over the test, or how much luck there is
        // in a round, so every possible value of those is averaged over. This is the closed form of that.
        const Double CST_LEVEL = 100, CST_DRIFT = 1.5, CST_SHAPE = 3, CST_USUAL_NOISE = .12;
        Int32 n = steps.Length;
        Double a = 1 / CST_LEVEL, b = 0, c = 1 / CST_DRIFT, u = 0, v = 0, squares = 0;
        for (Int32 i = 0; i < n; i++)
        {
            Double moment = n > 1 ? i / (n - 1.0) - .5 : 0;
            Double left = scores[i] + drop * Math.Pow(steps[i] - peak, 2);
            a += 1;
            b += moment;
            c += moment * moment;
            u += left;
            v += left * moment;
            squares += left * left;
        }
        Double size = a * c - b * b;
        Double explained = (c * u * u - 2 * b * u * v + a * v * v) / size;
        Double noise = CST_SHAPE * CST_USUAL_NOISE * CST_USUAL_NOISE + .5 * (squares - explained);
        return -.5 * Math.Log(size) - (CST_SHAPE + n / 2.0) * Math.Log(noise);
    }

    /// <summary>
    /// Picks speeds to try next, wide apart at first and then on both sides of the best so far.
    /// </summary>
    /// <param name="done">How many rounds have been played or planned.</param>
    /// <param name="best">The best speed so far.</param>
    /// <param name="start">The speed you came with.</param>
    /// <param name="last">The speed of the round before these.</param>
    /// <param name="random">Where the chance comes from.</param>
    /// <returns>Four or five speeds in the order to play them.</returns>
    /// <remarks>They are always a little off, so a speed from the test can't be mistaken for one you typed in.</remarks>
    public static List<Double> Next(Int32 done, Double best, Double start, Double last, Random random)
    {
        Boolean first = done < CST_FIRST_STEPS.Length;
        Double[] apart = first ? CST_FIRST_STEPS : CST_LATER_STEPS;
        Double spread = first ? .04 : .3;
        Double middle = first ? 0 : Math.Clamp(Math.Log2(best / start), -1.1, 1.1);
        Double before = Math.Log2(last / start);
        List<Double> steps = [.. apart.Select(s => middle + s + (random.NextDouble() - .5) * spread)];
        for (Int32 tries = 0; tries < 50; tries++)
        {
            steps = [.. steps.OrderBy(_ => random.Next())];
            // Two rounds in a row at about the same speed would say little, and an extreme speed is a bad first impression.
            Boolean repeats = Math.Abs(steps[0] - before) < .3;
            Boolean harsh = done == 0 && Math.Abs(steps[0]) > 1;
            if (!repeats && !harsh)
            {
                break;
            }
        }
        return [.. steps.Select(s => Math.Clamp(start * Math.Pow(2, s), CST_SLOWEST, CST_FASTEST))];
    }
}
