using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DevilDaggersTrainer;

public sealed record Advice(string Title, string Text);
public sealed record Spot(double T, double X, double Z);
public sealed record Ending(string Killer, double Unseen, List<Spot> Me, List<Spot> It, double LookX, double LookZ, List<double[]> Others);

// One number from one part of the run, next to what the record runs did in the same seconds.
public sealed record Cell(double Yours, double Low, double High, bool Worse);
public sealed record Part(int From, int To, string Name, List<Cell?> Cells,
    int Moving, double Behind, double Ahead, List<double[]> Aim);
public sealed record Level(int Number, int? Yours, double Low, double High);
public sealed record Scrape(string Name, double At, int Segments, double? Wait, double? Took);
// Spider Is that came in together. Took is from when they came in to when the last one died, null while any lived.
public sealed record SpiderSet(double At, int Spiders, int Killed, double? Took, int Shotguns, int Rapid);

// Everything the page shows about one run.
public sealed record Report(
    string Id, DateTime Ended, double Seconds, string Arena, string Death, int Gems, int Kills, bool Compared,
    int[] GemLine, int[] HomingLine, int[] SkullLine, int[] SquidLine, int Step, int Lost, double HitRate,
    List<Part> Parts, List<Level> Levels, List<Scrape> Scrapes, List<SpiderSet> Sets,
    int Moving, double Behind, double Ahead, double BehindLow, double BehindHigh, List<double[]> Aim,
    Ending? End, bool Record, bool OldFormat, Advice Fix, List<Advice> Also);

// Reads a run and works out where it fell behind the record runs, using only what the replay recorded.
public static class Coach
{
    private const int Opening = 52, Centipede = 114, SixSquids = 229, Trio = 259, Leviathan = 350;
    private static readonly string[] Deaths = ["Falling off", "Skull I", "Skull II", "Skull III", "Spiderling", "Skull IV", "Squid I", "Squid II", "Squid III", "Centipede", "Gigapede", "Spider I", "Spider II", "Leviathan", "The Orb", "Thorn", "Ghostpede"];
    private static readonly (int From, int To, string Name)[] Stretches =
        [(0, Opening, "Opening"), (Opening, Centipede, "Farm"), (Centipede, SixSquids, "After the Centipede"), (SixSquids, Leviathan, "Six Squids and Gigapedes"), (Leviathan, 600, "Leviathan and first loops"), (600, 900, "Loops"), (900, 2000, "Late loops")];

    // What gets compared. Enough says whether there was enough of it to judge. Slack is the
    // smallest gap worth talking about, so a tight group of record runs can't make a tiny slip look big.
    private sealed record Measure(string Name, bool MoreIsBetter, double Slack, Func<Timeline, int, int, double> Of, Func<Timeline, int, int, bool> Enough);

    private static readonly Measure
        Gems = new("Gems", true, 4, (t, a, b) => t.Between(Count.Gems, a, b), (_, a, b) => b - a >= 25),
        Lost = new("Gems lost", false, 3, (t, a, b) => t.Between(Count.Lost, a, b), (_, a, b) => b - a >= 15),
        HitRate = new("Rapid fire hit", true, 6, (t, a, b) => Percent(t.Between(Count.Hit, a, b), t.Between(Count.Fired, a, b)), (t, a, b) => t.Between(Count.Fired, a, b) >= 200),
        Behind = new("Shots behind", false, 6, (t, a, b) => Percent(t.Between(Count.Behind, a, b), t.Between(Count.Moving, a, b)), (t, a, b) => t.Between(Count.Moving, a, b) >= 40),
        Breaks = new("Breaks a minute", true, 10, (t, a, b) => 60.0 * t.Between(Count.Breaks, a, b) / Math.Max(1, b - a), (_, a, b) => b - a >= 25),
        Crowd = new("Skulls per Squid", false, 1.5, (t, a, b) => t.Average(Count.Skulls, a, b) / Math.Max(.5, t.Average(Count.Squids, a, b)), (t, a, b) => b - a >= 20 && t.Average(Count.Squids, a, b) >= 1),
        Shotguns = new("Shotguns", false, 3, (t, a, b) => t.Between(Count.Shotguns, a, b), (_, a, b) => a == Opening && b - a >= 20),
        Homing = new("Homing fired", false, 10, (t, a, b) => t.Between(Count.HomingUsed, a, b), (_, a, _) => a < 600);
    private static readonly Measure[] Shown = [Gems, Lost, HitRate, Behind, Breaks, Crowd], All = [.. Shown, Shotguns, Homing];
    // How you shoot, not what came of it. A top run can do these its own way, so they never come first.
    private static readonly Measure[] Habits = [HitRate, Behind, Breaks];

    public static string[] Columns => [.. Shown.Select(m => m.Name)];

    public static string Name(Kind kind) => kind switch
    {
        Kind.SkullI => "Skull I", Kind.SkullII => "Skull II", Kind.SkullIII => "Skull III", Kind.SkullIV => "Skull IV",
        Kind.SquidI => "Squid I", Kind.SquidII => "Squid II", Kind.SquidIII => "Squid III", Kind.SpiderI => "Spider I", Kind.SpiderII => "Spider II", _ => kind.ToString(),
    };

    public static Report Study(Replay run, string arena, DateTime? ended = null, double diedAt = 0)
    {
        List<double[]> aim = [];
        Timeline mine = Timeline.Of(run, aim);
        int last = mine.Seconds, step = Math.Max(1, (last + 239) / 240);
        bool compared = arena == "normal" && run.StartTime < 1 && last >= 15;
        int[] Line(Count what) => [.. Enumerable.Range(0, last / step + 1).Select(i => mine[what, i * step])];

        List<Part> parts = [];
        List<(double Score, Measure What, int From, int To)> behind = [];
        foreach ((int from, int until, string name) in compared ? Stretches : [])
        {
            int to = Math.Min(until, last);
            if (to - from < 15) continue;
            Cell? Compare(Measure m)
            {
                if (!m.Enough(mine, from, to) || Records.Range(to, t => m.Of(t, from, to)) is not var (low, mid, high)) return null;
                double yours = m.Of(mine, from, to), gap = m.MoreIsBetter ? low - yours : yours - high;
                double size = Math.Abs(yours - mid) / Math.Max(m.Slack, m == Gems || m == Lost ? mid / 10 : 0);
                bool worse = gap > 0 && size >= 1;
                // A long stretch tells more than a short one. Early trouble causes the later trouble,
                // and gems are what everything else is for, so those come first.
                if (worse) behind.Add((Math.Min(size, 5) * Math.Sqrt(Math.Min(1, (to - from) / 60.0)) / (1 + from / 300.0) * (m == Gems ? 1.5 : 1), m, from, to));
                return new Cell(Math.Round(yours, 1), Math.Round(low, 1), Math.Round(high, 1), worse);
            }
            Cell?[] cells = [.. All.Select(Compare)];
            // Timeline adds points in replay order. Slice by cumulative shot count before
            // sampling so that a short phase still has its own representative plot.
            int first = mine[Count.Moving, from], count = mine.Between(Count.Moving, from, to);
            parts.Add(new Part(from, to, name, [.. cells.Take(Shown.Length)], count,
                Share(mine.Between(Count.Behind, from, to), count), Share(mine.Between(Count.Ahead, from, to), count),
                Thin(aim.GetRange(first, count), 260)));
        }

        List<Level> levels = [];
        if (compared)
            foreach ((int number, Count what, int goal) in new[] { (2, Count.Gems, 10), (3, Count.Gems, 70), (4, Count.Homing, 150) })
            {
                double[] theirs = [.. Records.All.Select(t => t.Reached(what, goal)).OfType<int>().Select(s => (double)s).Order()];
                if (theirs.Length > 4 && (last >= theirs[0] || mine.Reached(what, goal) != null))
                    levels.Add(new Level(number, mine.Reached(what, goal), theirs[theirs.Length / 10], theirs[^(theirs.Length / 10 + 1)]));
            }

        double began = run.Began > 0 ? run.Began : run.StartTime;
        List<Scrape> scrapes = [.. run.Enemies.Where(e => e.Kind == Kind.Gigapede).Select(e => new Scrape(Name(e.Kind), Math.Round(began + e.From / 60.0, 1), e.Breaks.Count,
            e.Breaks.Count > 0 ? Math.Round((e.Breaks[0] - e.From) / 60.0, 1) : null, e.KilledAt is { } done ? Math.Round((done - e.Breaks[0]) / 60.0, 1) : null))];
        List<SpiderSet> sets = arena == "spiders" ? SpiderSets(run, began) : [];

        int moving = mine[Count.Moving, last];
        (double Low, double Mid, double High) usual = Records.Range(Math.Min(last, 1000), t => Behind.Of(t, 0, Math.Min(last, 1000))) ?? default;
        Ending? end = Final(run, run.Eye(), run.Look());
        double seconds = Math.Round(run.Began > 0 ? run.Began + run.Ticks.Count / 60.0 : run.StartTime + run.Time, 2);

        List<(double Score, Advice Text)> fixes = [], habits = [];
        foreach (var group in behind.GroupBy(b => b.What))
        {
            // Show the worst stretch, except for gems, where the first slip is what the later ones come from.
            var shown = group.Key == Gems ? group.First() : group.MaxBy(b => b.Score);
            (Habits.Contains(group.Key) ? habits : fixes).Add((group.Max(b => b.Score), Explain(shown.What, mine, shown.From, shown.To)));
        }
        if (last >= 15 && end is { Unseen: >= 1 }) fixes.Add((1.2, new($"{end.Killer} from out of view", $"The {end.Killer} that ended it was out of view for {end.Unseen:0.0} of the last 2 seconds.")));
        if (!compared && scrapes.Count > 0) fixes.Add((5, AboutScrapes(scrapes)));
        if (sets.Count > 0) fixes.Add((10, AboutSpiders(sets)));
        if (arena == Arenas.Late) fixes.Add((10, new($"You reached {Math.Floor(seconds):0}", $"That's {seconds - began:0.0} seconds from your start at {began:0}.")));
        if (arena == Arenas.Death && diedAt > 0)
            fixes.Add((10, seconds > diedAt ? new("You got past it", $"You reached {seconds:0.0}. Last time you died at {diedAt:0.0}.") : new("Not past it yet", $"You reached {seconds:0.0}. Last time you died at {diedAt:0.0}.")));
        List<Advice> all = [.. fixes.OrderByDescending(f => f.Score).Select(f => f.Text)];
        if (all.Count == 0)
            all.Add(last < 15 ? new("Too short to compare", "The coach needs at least 15 seconds.")
                : !compared ? new("Practice run", "Only runs in the normal game are compared with the record runs.")
                : end != null ? new($"On pace until the {end.Killer}", $"Your gems and skulls were in the range of the record runs for all {last} seconds. The {end.Killer} that ended it was in view, so it came down to the dodge.")
                : new("On record pace", $"Your gems and skulls were in the range of the record runs for all {last} seconds."));
        all.AddRange(habits.OrderByDescending(h => h.Score).Select(h => h.Text));
        return new Report(run.Key, ended ?? run.Ended, seconds, arena, run.Death >= 0 && run.Death < Deaths.Length ? Deaths[run.Death] : "Unknown", run.Gems, run.Kills, compared,
            Line(Count.Gems), Line(Count.Homing), Line(Count.Skulls), Line(Count.Squids), step, mine[Count.Lost, last], Math.Round(HitRate.Of(mine, 0, last)),
            parts, levels, scrapes, sets,
            moving, Share(mine[Count.Behind, last], moving), Share(mine[Count.Ahead, last], moving), Math.Round(usual.Low), Math.Round(usual.High), Thin(aim.GetRange(0, moving), 260),
            end, run.Player != null, run.SkullGap > 70, all[0], all[1..Math.Min(4, all.Count)]);
    }

    // Says what happened, what the record runs did in the same seconds, and what to do about it.
    private static Advice Explain(Measure what, Timeline mine, int from, int to)
    {
        (double low, double mid, double high) = Records.Range(to, t => what.Of(t, from, to))!.Value;
        double yours = what.Of(mine, from, to);
        string when = from == 0 ? $"in the first {to} seconds" : $"from {from} to {to} seconds", theirs = low == high ? $"{low:0}" : $"{low:0} to {high:0}";
        if (what == Gems)
        {
            if (to >= Trio + 10 && from == SixSquids && Records.Range(Trio, t => t[Count.Homing, Trio]) is var (_, bank, _) && mine[Count.Homing, Trio] < 100)
                return new("Bring more into the Gigapedes", $"You had {mine[Count.Homing, Trio]} homing when they came at {Trio} seconds. Record runs have about {bank:0}. With 100 you get level 4 on the first scrape.");
            double squids = mine.Average(Count.Squids, from, to);
            (_, double usual, _) = Records.Range(to, t => t.Average(Count.Squids, from, to))!.Value;
            bool few = to <= SixSquids && squids < usual / 2;
            string leave = $"You had {squids:0.0} Squids alive on average and they keep {usual:0.0}, so leave more of them up.";
            if (to == Centipede && Records.Range(to, t => t[Count.Gems, to]) is var (_, theirGems, _) && mine[Count.Gems, to] < theirGems)
                return new("Farm more before the Centipede", $"You had {mine[Count.Gems, to]} gems when it came at {to} seconds. Record runs have about {theirGems:0}, and 45 makes you level 3 as it dies.{(few ? " " + leave : "")}");
            string why = mine.Between(Count.Lost, from, to) >= (mid - yours) / 2 ? $"You let {mine.Between(Count.Lost, from, to)} more disappear."
                : few ? leave
                : Missed(mine, from, to) ?? "The gems are in the Skull IIs and IIIs, so take those first when a Squid lets them out.";
            return new("Behind on gems", $"You picked up {yours:0} {when}. Record runs get about {mid:0}. {why}");
        }
        if (what == Lost)
            return new("Stop losing gems", $"{yours:0} gems disappeared {when}. Record runs lose {(high < 1 ? "none" : theirs)}. They go after 10 seconds, so let go of rapid fire between targets and they come to you.");
        if (what == HitRate)
        {
            string aim = Behind.Enough(mine, from, to) && Behind.Of(mine, from, to) > 20 ? $" {Behind.Of(mine, from, to):0}% of your shots at moving skulls were behind them." : "";
            return new("Waste fewer daggers", $"{yours:0}% of your rapid fire hit {when}. Record runs land {theirs}%.{aim}");
        }
        if (what == Behind)
            return new("Lead the skulls.", $"{yours:0}% of your shots at moving skulls went behind them {when}. Record runs are behind {theirs}% of the time. Aim a little farther ahead as each skull crosses your view.");
        if (what == Breaks)
            return new("Let go more often", $"You broke your rapid fire {yours:0} times a minute {when}. Record runs do it {theirs} times. Every break pulls loose gems toward you.");
        if (what == Shotguns)
            return new("Keep the shotgun out of the farm", $"You fired it {yours:0} times {when}. Record runs fire it {theirs}. The blast throws gems away and the level 2 spread is weak.");
        if (what == Homing)
            return new("Bank your homing", $"You fired {yours:0} homing {when}. Record runs fire {(high < 1 ? "none" : "almost none")} until about 600 seconds.");
        // Skulls per Squid. Point at the moment it got furthest out of hand.
        int worst = Enumerable.Range(from, to - from + 1).MaxBy(s => mine[Count.Skulls, s] - (Records.Range(s, t => t[Count.Skulls, s])?.High ?? 0));
        double up = Records.Range(worst, t => t[Count.Skulls, worst])!.Value.Mid, squidsUp = Records.Range(worst, t => t[Count.Squids, worst])!.Value.Mid;
        string yourSquids = mine[Count.Squids, worst] == 1 ? "1 Squid" : $"{mine[Count.Squids, worst]} Squids";
        return new("Clear the skulls sooner", $"At {worst} seconds you had {mine[Count.Skulls, worst]} skulls up with {yourSquids} alive. Record runs had {(up < 1 ? "cleared theirs" : $"about {up:0}")} with {squidsUp:0}. {(to <= SixSquids ? "Leave the Squids and kill" : "Kill")} every skull as it comes out.");
    }

    // Missing a lot is worth a mention when it cost gems. Null when the hit rate was fine.
    private static string? Missed(Timeline mine, int from, int to)
    {
        if (!HitRate.Enough(mine, from, to) || Records.Range(to, t => HitRate.Of(t, from, to)) is not var (low, _, high)) return null;
        double yours = HitRate.Of(mine, from, to);
        return yours < low - HitRate.Slack ? $"{yours:0}% of your rapid fire hit there, and record runs land {low:0} to {high:0}%." : null;
    }

    private static Advice AboutScrapes(List<Scrape> all)
    {
        double[] clean = [.. all.Select(s => s.Took).OfType<double>().Order()];
        return clean.Length == 0 ? new("No full scrape yet", $"Your best took {all.Max(s => s.Segments)} of 50 segments. Record runs take all 50 in about 4 to 5 seconds.")
            : new(clean[0] <= 5 ? "Clean scrape" : "Finish the scrape in one pass", $"Your fastest took {clean[0]:0.0} seconds from the first segment to the last, and {clean.Length} of {all.Count} died. Record runs take about 4 to 5 seconds when it goes well.");
    }

    /// <summary>
    /// Splits the Spider Is into the sets they came in, and counts the shots each set took.
    /// </summary>
    /// <param name="run">A run in the spider shotgun arena.</param>
    /// <param name="began">The second on the clock at the start.</param>
    /// <returns>The sets in the order they came.</returns>
    private static List<SpiderSet> SpiderSets(Replay run, double began)
    {
        // A set comes in on one tick, so a second apart is a new set.
        List<List<Enemy>> sets = [];
        foreach (Enemy spider in run.Enemies.Where(e => e.Kind == Kind.SpiderI).OrderBy(e => e.From))
        {
            if (sets.Count == 0 || spider.From - sets[^1][0].From > 60)
            {
                sets.Add([]);
            }
            sets[^1].Add(spider);
        }
        Dictionary<int, int> setOf = [];
        for (int i = 0; i < sets.Count; i++)
        {
            foreach (Enemy spider in sets[i])
            {
                setOf[spider.Id] = i;
            }
        }

        // A shot belongs to the set it hit. One that hit no spider goes to the oldest set still up,
        // so misses count against the set you were working on and nothing is counted twice when sets overlap.
        int[] shotguns = new int[sets.Count], rapid = new int[sets.Count];
        foreach (IGrouping<int, Dagger> burst in run.Daggers.Where(d => !d.Homing).GroupBy(d => d.Tick))
        {
            int tick = burst.Key;
            int set = burst.Select(d => setOf.GetValueOrDefault(d.Target, -1)).FirstOrDefault(i => i >= 0, -1);
            if (set < 0)
            {
                set = sets.FindIndex(s => s[0].From <= tick && s.Any(spider => spider.KilledAt == null || spider.KilledAt >= tick));
            }
            if (set < 0)
            {
                continue;
            }
            if (burst.First().Shotgun)
            {
                shotguns[set]++;
            }
            else
            {
                rapid[set] += burst.Count();
            }
        }

        List<SpiderSet> all = [];
        for (int i = 0; i < sets.Count; i++)
        {
            List<Enemy> set = sets[i];
            int from = set[0].From, killed = set.Count(spider => spider.KilledAt != null);
            double? took = null;
            if (killed == set.Count)
            {
                took = Math.Round((set.Max(spider => spider.KilledAt!.Value) - from) / 60.0, 2);
            }
            all.Add(new SpiderSet(Math.Round(began + from / 60.0, 1), set.Count, killed, took, shotguns[i], rapid[i]));
        }
        return all;
    }

    /// <summary>
    /// Sums up how quickly the sets died and how many shotguns they took.
    /// </summary>
    /// <param name="all">The sets of the run.</param>
    /// <returns>The advice to show first.</returns>
    private static Advice AboutSpiders(List<SpiderSet> all)
    {
        SpiderSet[] cleared = [.. all.Where(s => s.Took != null)];
        if (cleared.Length == 0)
        {
            return new("No set cleared yet", $"You killed {all.Sum(s => s.Killed)} of {all.Sum(s => s.Spiders)} Spider Is. A set counts once every spider in it is dead.");
        }
        double took = cleared.Average(s => s.Took!.Value), shots = cleared.Average(s => s.Shotguns), fastest = cleared.Min(s => s.Took!.Value);
        return new($"{took:0.00} seconds a set", $"You cleared {cleared.Length} of {all.Count} sets with {shots:0.0} shotguns a set on average. Your fastest took {fastest:0.00} seconds.");
    }

    private static double Percent(int part, int all) => all == 0 ? 0 : 100.0 * part / all;

    // The last moments, seen from above.
    private static Ending? Final(Replay run, Func<int, Vector3> eye, Vector3[] look)
    {
        int end = run.Ticks.Count - 1;
        Kind? wanted = run.Death is >= 1 and <= 5 ? (Kind)run.Death : null;
        if (wanted == null || end < 60) return null;
        Enemy? killer = null;
        float near = 12;
        foreach (Enemy e in run.Enemies)
        {
            if (e.Kind != wanted || e.From >= end || e.Until < end - 2 || e.Where(end) is not { } w || Vector3.Distance(w.At, eye(end)) is var d && d >= near) continue;
            (killer, near) = (e, d);
        }
        if (killer == null) return null;
        List<Spot> me = [], it = [];
        int unseen = 0;
        for (int t = Math.Max(0, end - 120); t <= end; t++)
        {
            Vector3 here = eye(t);
            if (killer.Where(t) is { } w && t >= killer.From)
            {
                if (t > end - 120 && Aside(look[t], w.At - here) > 60) unseen++;
                if ((end - t) % 6 == 0) it.Add(new(Math.Round((t - end) / 60.0, 2), Math.Round(w.At.X, 1), Math.Round(w.At.Z, 1)));
            }
            if ((end - t) % 6 == 0) me.Add(new(Math.Round((t - end) / 60.0, 2), Math.Round(here.X, 1), Math.Round(here.Z, 1)));
        }
        List<double[]> others = [];
        foreach (Enemy e in run.Enemies)
            if (e.IsSkull && e != killer && e.From < end && e.Until >= end && e.Where(end) is { } w && Vector3.Distance(w.At, eye(end)) < 40)
                others.Add([Math.Round(w.At.X, 1), Math.Round(w.At.Z, 1)]);
        return new Ending(Name(killer.Kind), Math.Round(unseen / 60.0, 1), me, it, Math.Round(look[end].X, 3), Math.Round(look[end].Z, 3), others);
    }

    // How far to the side something is, ignoring height.
    private static double Aside(Vector3 look, Vector3 to) => Replay.Angle(new(look.X, 0, look.Z), new(to.X, 0, to.Z));

    private static double Share(int part, int all) => all == 0 ? 0 : Math.Round(100.0 * part / all);

    private static List<double[]> Thin(List<double[]> all, int most) =>
        all.Count <= most ? all : [.. Enumerable.Range(0, most).Select(i => all[(int)((long)i * all.Count / most)])];
}
