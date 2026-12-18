using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace DevilDaggersTrainer;

public sealed class AimDrill
{
    public sealed class Reading
    {
        public int Hits, Misses;
        public double Saved;
        public double Score => Hits + Saved / 2 - Misses * .5;
    }

    public record Result(double Factor, Reading First, Reading Second)
    {
        public int Hits => First.Hits + Second.Hits;
        public int Misses => First.Misses + Second.Misses;
        public double AverageAlive => (60 - First.Saved - Second.Saved) / 20;
        public double Score => First.Score + Second.Score;
    }

    private readonly double[] _order = [.85, 1, 1.15];
    private readonly Reading[] _readings = new Reading[6];
    private readonly List<Point>[] _layouts = [Layout(), Layout()];
    private int _wave = -1;
    public const double Radius = .062;
    public double Baseline { get; }
    public int Round { get; private set; }
    public bool Finished => Round == 6;
    public double Factor => _order[Math.Min(Round, 5 - Round)];
    public Point Aim { get; private set; }
    public List<Point> Targets { get; } = [];

    public AimDrill(double baseline)
    {
        Baseline = baseline;
        Random.Shared.Shuffle(_order);
        RestartRound();
    }

    private static List<Point> Layout()
    {
        List<Point> points = [];
        while (points.Count < 15)
        {
            Point p = new(Random.Shared.NextDouble() * 1.6 - .8, Random.Shared.NextDouble() * 1.3 - .65);
            if ((p - new Point()).Length > .18 && points.TakeLast(points.Count % 3).All(q => (p - q).Length > .29))
                points.Add(p);
        }
        return points;
    }

    public void RestartRound()
    {
        _readings[Round] = new();
        Aim = default;
        Targets.Clear();
        _wave = -1;
    }

    // Elapsed seconds exclude the ready countdown. Restart the clock at each round boundary.
    public void Update(double elapsed)
    {
        if (Finished || elapsed < 0) return;
        if (elapsed >= 10)
        {
            Round++;
            if (!Finished) RestartRound();
            return;
        }
        int wave = (int)(elapsed / 2);
        if (_wave == wave) return;
        _wave = wave;
        Targets.Clear();
        Targets.AddRange(_layouts[Round / 3].GetRange(3 * wave, 3));
    }

    public void Move(int dx, int dy)
    {
        // Replay.Look converts mouse counts to radians at this rate.
        double gain = Baseline * .006 * Factor;
        Aim = new(Math.Clamp(Aim.X + dx * gain, -.98, .98), Math.Clamp(Aim.Y + dy * gain, -.98, .98));
    }

    public void Fire(double elapsed)
    {
        if (Finished || Targets.Count == 0) return;
        Reading reading = _readings[Round];
        int index = Targets.FindIndex(p => (p - Aim).Length <= Radius);
        if (index < 0) reading.Misses++;
        else
        {
            Targets.RemoveAt(index);
            reading.Hits++;
            reading.Saved += 2 - elapsed % 2;
        }
    }

    public Result[] Results() => [.. _order.Select((factor, i) =>
        new Result(factor, _readings[i], _readings[5 - i])).OrderByDescending(r => r.Score)];

    public static bool Clear(Result[] rows) => rows[0].Hits >= 10 && rows[0].Score - rows[1].Score >= 2
        && rows.Skip(1).All(r => rows[0].First.Score > r.First.Score && rows[0].Second.Score > r.Second.Score);
}
