using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace DevilDaggersTrainer;

public sealed class Settings
{
    private static readonly string At = Path.Combine(Places.Data, "settings.json");
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public bool HidingBar { get; set; } = true;        // the homing gauge gets harder
    [JsonIgnore] public Boolean Blind { get; set; }    // not saved, so the bars are back every time the trainer opens
    public string HomingNumbers { get; set; } = DevilDaggersTrainer.HomingNumbers.CST_USUAL;
    public int StartAt { get; set; } = 259;            // the late start
    public int StartHoming { get; set; } = Controls.CST_FROM_GEMS;   // or CST_LIKE_BEST, or your own homing from 0 up
    public Int32 StartFarmed { get; set; }             // the gems farmed by then, on top of those without farming
    public Boolean LeviathanBack { get; set; }         // puts the Leviathan back in starts after it came in
    public List<SavedStart> SavedStarts { get; set; } = [];
    public Int32 GigapedeLevel { get; set; } = 3;      // the hand for the Gigapede scrapes, 3 or 4
    public Int32 GigapedesAtOnce { get; set; } = 1;    // how many come in together
    public Int32 GigapedeGap { get; set; } = 15;       // the seconds from one wave to the next
    public bool BestDeath { get; set; }                // replays your best run's death, not your last run's
    public Boolean AgainstBest { get; set; } = true;   // gems and homing against your best run, by the game's gem counter
    public Boolean? NormalCounts { get; set; }         // gems lost, eaten and farmed in the normal game, by the same counter
    public Boolean LateLost { get; set; } = true;      // the gems lost in a late start, by the game's gem counter
    public Boolean LateShotgun { get; set; }           // the shotgun bar in a late start
    public List<MadeArena> Made { get; set; } = [];    // the latest arenas made here, so they are known again next time
    public string GameFolder { get; set; } = Places.CST_USUAL_GAME_FOLDER;

    public static Settings Load()
    {
        try
        {
            Settings settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(At)) ?? new();
            // One switch used to cover both, so settings from then keep the counts the way they were.
            settings.NormalCounts ??= settings.AgainstBest;
            return settings;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    // Asks Steam when the game isn't where it was last time. False when it can't be found.
    public bool FindGame()
    {
        if (!Steam.HasGame(GameFolder) && Steam.FindGame() is { } found) GameFolder = found;
        return Steam.HasGame(GameFolder);
    }

    public void Save()
    {
        try { File.WriteAllText(At, JsonSerializer.Serialize(this, Pretty)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

// A late start you gave a name. Homing and farmed mean the same as in the settings.
public sealed record SavedStart(String Name, Int32 At, Int32 Homing, Int32 Farmed, Boolean Leviathan);

// An arena made here for a late start. The goal is the second you died at, or 0 without one.
public sealed record MadeArena(string Hash, string Name, double Goal);

// Swaps the arena the game loads. It reads mods/survival each time a run starts, so this works
// while the game is open. Without that file the game plays its normal arena.
public static class Arenas
{
    public static readonly (string File, string Name)[] All = [("shotgun", "Shotgun practice, no enemies"), ("homing", "Homing release gauge, level 4"), ("gigapedes", "Gigapede scrapes")];
    public const string Late = "late", Death = "death", Gigapedes = "gigapedes";
    private const string Normal = "569fea";
    private const int MadeToKeep = 500;
    private static readonly ConcurrentDictionary<string, MadeArena> Made = [];
    private static readonly string Folder = Path.Combine(Places.Shipped, "arenas");
    private static readonly Dictionary<string, string> Known = All.Where(a => File.Exists(Path.Combine(Folder, a.File)))
        .SelectMany(a => a.File == Gigapedes ? new[] { (Arena: Shipped(a.File), a.File), (Arena: LateStart.WithGear(Shipped(a.File), new Gear(Hand: 3, Gems: 100)), a.File) } : [(Arena: Shipped(a.File), a.File)])
        .ToDictionary(a => Hash(a.Arena), a => a.File);

    private static byte[] Shipped(string arena) => File.ReadAllBytes(Path.Combine(Folder, arena));

    // Neither hand collects gems or has homing, so level 3 never turns into level 4.
    private static byte[] GigapedesFor(Settings settings)
    {
        return LateStart.Gigapedes(Shipped(Gigapedes), new Gear(settings.GigapedeLevel == 4 ? 4 : 3, Gear.CST_NO_GEMS), Math.Max(1, settings.GigapedesAtOnce), Math.Max(1, settings.GigapedeGap));
    }

    private static string Hash(byte[] arena) => Convert.ToHexStringLower(MD5.HashData(arena));

    public static string NameOf(byte[] arena) => NameOfHash(Hash(arena));

    public static string NameOfHash(string hash) => hash.StartsWith(Normal) ? "normal" : Made.TryGetValue(hash, out MadeArena? made) ? made.Name : Known.GetValueOrDefault(hash, "custom");

    public static MadeArena? MadeFor(byte[] arena) => Made.GetValueOrDefault(Hash(arena));

    public static void Remember(Settings settings) { foreach (MadeArena made in settings.Made) Made[made.Hash] = made; }

    // The arena that comes with the game, or null when it isn't the one this was made for.
    public static byte[]? FromGame(Settings settings)
    {
        try { return File.ReadAllBytes(Path.Combine(settings.GameFolder, "dd", "survival")) is var arena && Hash(arena).StartsWith(Normal) ? arena : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // Whether the run in play started in exactly what is installed. A late start or the Gigapedes can change and keep their name.
    public static bool IsLatest(Settings settings, string? hash)
    {
        if (hash == null) return true;
        string name = NameOfHash(hash);
        if (name == Gigapedes) return hash == Hash(GigapedesFor(settings));
        return settings.Made.LastOrDefault(m => m.Name == name) is not { } made || made.Hash == hash;
    }

    private static string Slot(Settings settings) => Path.Combine(settings.GameFolder, "mods", "survival");

    // What a run started now would load. "normal" when nothing is installed.
    public static string Current(Settings settings)
    {
        try { return File.Exists(Slot(settings)) ? NameOf(File.ReadAllBytes(Slot(settings))) : "normal"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "custom"; }
    }

    public static bool UseMade(Settings settings, string name, byte[] arena, double goal)
    {
        MadeArena made = new(Hash(arena), name, goal);
        if (!Install(settings, slot => File.WriteAllBytes(slot, arena))) return false;
        Made[made.Hash] = made;
        settings.Made = [.. settings.Made.Where(m => m.Hash != made.Hash).TakeLast(MadeToKeep - 1), made];
        settings.Save();
        return true;
    }

    public static bool Use(Settings settings, string arena) => arena switch
    {
        "normal" => Install(settings, null),
        Gigapedes => UseMade(settings, arena, GigapedesFor(settings), goal: 0),
        _ => Install(settings, slot => File.Copy(Path.Combine(Folder, arena), slot, true)),
    };

    // Gigapedes installed by an older version can differ from how they are set now. False when they couldn't be replaced.
    public static bool RenewGigapedes(Settings settings)
    {
        try { return Current(settings) != Gigapedes || IsLatest(settings, Hash(File.ReadAllBytes(Slot(settings)))) || Use(settings, Gigapedes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // Nothing to put there means the game goes back to its own arena.
    private static bool Install(Settings settings, Action<string>? put)
    {
        string slot = Slot(settings);
        try
        {
            if (put == null && !File.Exists(slot)) return true;
            // Somebody else's arena is kept, not thrown away.
            if (Current(settings) == "custom" && File.Exists(slot)) File.Copy(slot, slot + "-before-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            if (put == null) { File.Delete(slot); return true; }
            // Not every install comes with a mods folder.
            Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
            put(slot);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

// Keeps your runs, has the coach read each one, and writes what the page shows.
public sealed class Runs
{
    private const int Remember = 40;
    private static readonly string Folder = Path.Combine(Places.Data, "runs"), Page = Path.Combine(Places.Data, "coach-data.js");
    private static readonly string GameSaves = Places.GameSaves;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Default };

    private readonly BlockingCollection<byte[]?> _work = [];
    private readonly Dictionary<string, Report> _reports = [];
    private readonly HashSet<string> _readFiles = [];

    public Action<string>? Log;
    public Action<Report>? Studied;     // only for runs that just ended
    public DeathPoint? LastDeath => Volatile.Read(ref _last);
    public DeathPoint? BestDeath => Volatile.Read(ref _best);
    private DeathPoint? _last, _best;

    /// <summary>
    /// Your longest run in the normal game, to hold the one in play up against. Null until there is one.
    /// </summary>
    public Pace? BestPace => Volatile.Read(ref _pace);
    private Pace? _pace;

    public void Start() => new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

    public void Add(byte[] replay) => _work.Add(replay);

    // The game saves normal runs by itself, so look there too.
    public void LookForSaved() { if (_work.Count == 0) _work.Add(null); }

    private void Work()
    {
        try { Directory.CreateDirectory(Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not make the runs folder"); }
        string[] kept = [.. Files(Folder).OrderByDescending(File.GetLastWriteTimeUtc)];
        foreach (string file in kept.Take(Remember)) Study(Load(file), false, false, File.GetLastWriteTime(file));
        // The best run is always read, however old it is, and so is the one it beat. Longest first, so this can stop early.
        foreach (string file in kept.Skip(Remember).OrderByDescending(Length))
        {
            if (Best is { } best && Length(file) < 60 * (Beaten(best, _reports.Values).Previous?.Seconds ?? 0)) break;
            // One played after the best run can't be the one it beat.
            if (Best is { } top && Length(file) < 60 * top.Seconds && File.GetLastWriteTime(file) > top.Ended) continue;
            Study(Load(file), false, false, File.GetLastWriteTime(file));
        }
        foreach (string file in Files(GameSaves)) { _readFiles.Add(file); Study(Load(file), true, false); }
        Write();
        foreach (byte[]? replay in _work.GetConsumingEnumerable())
        {
            if (replay != null) { if (Study(replay, true, true)) Write(); continue; }
            foreach (string file in Files(GameSaves).Where(f => !_readFiles.Contains(f)).ToArray())
            {
                // A file still being written can't be read yet. It gets another try next time.
                if (Load(file) is not { } saved) continue;
                try { if (Study(saved, true, true)) Write(); } finally { _readFiles.Add(file); }
            }
        }
    }

    private static IEnumerable<string> Files(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.ddreplay") : [];

    // The file name ends with how many ticks the run took.
    private static int Length(string file) => int.TryParse(Path.GetFileNameWithoutExtension(file).Split('-')[^1], out int ticks) ? ticks : 0;

    // Keeps the latest and the longest run to go back to. A record doesn't say when it was played, so it is never the latest.
    private void RememberDeath(Replay run, string arena)
    {
        if (arena is not ("normal" or Arenas.Late) || LateStart.DeathOf(run, run.Ended) is not { } death) return;
        if (run.Player == null && (_last == null || death.Ended >= _last.Ended)) Volatile.Write(ref _last, death);
        if (arena == "normal" && (_best == null || death.At > _best.At)) Volatile.Write(ref _best, death);
    }

    /// <summary>
    /// Keeps the run as the one to compare with when it lasted longer than the one kept so far.
    /// </summary>
    /// <param name="run">A run just read.</param>
    /// <param name="arena">The arena it was played in.</param>
    private void RememberPace(Replay run, String arena)
    {
        if (arena != "normal")
        {
            return;
        }
        Pace? kept = _pace;
        if (kept != null && kept.Ticks >= run.Ticks.Count)
        {
            return;
        }
        Volatile.Write(ref _pace, Pace.Of(run));
        Log?.Invoke($"gems and homing now compared with the {run.Ticks.Count / 60.0:0.00} second run {run.Key}");
    }

    private static byte[]? Load(string file)
    {
        try { return File.ReadAllBytes(file) is { Length: > 100 } read ? read : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private bool Study(byte[]? file, bool keep, bool justEnded, DateTime? read = null)
    {
        if (file == null) return false;
        try
        {
            Replay run = new(file);
            if (_reports.ContainsKey(run.Key) || run.Ticks.Count < 60) return false;
            string arena = run.Player != null ? "normal" : Arenas.NameOf(run.Arena);
            // A record doesn't say when it was played, so it goes by when it was first read.
            Report report = Coach.Study(run, arena, run.Player != null ? read ?? DateTime.Now : null, Arenas.MadeFor(run.Arena)?.Goal ?? 0);
            _reports[run.Key] = report;
            RememberDeath(run, arena);
            RememberPace(run, arena);
            if (keep) File.WriteAllBytes(Path.Combine(Folder, run.Key + ".ddreplay"), file);
            if (!justEnded) return true;
            Log?.Invoke($"coach read a {report.Seconds:0.0} second run in the {report.Arena} arena. {report.Fix.Title}");
            Studied?.Invoke(report);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException)
        {
            Log?.Invoke("could not read a run. " + e.Message);
            return false;
        }
    }

    // What the record runs had at each moment, for the shaded part of the graphs.
    private static object Bands(IEnumerable<Report> runs)
    {
        int last = (int)Math.Min(1200, runs.Where(r => r.Compared).Select(r => r.Seconds).DefaultIfEmpty(0).Max()) + 4, step = last < 300 ? 1 : 4;
        double[][] Band(Count what) => [.. Enumerable.Range(0, last / step + 1).Select(i => Records.Range(i * step, t => t[what, i * step])).TakeWhile(r => r != null).Select(r => new[] { r!.Value.Low, r.Value.Mid, r.Value.High })];
        return new { step, gemLine = Band(Count.Gems), homingLine = Band(Count.Homing), skullLine = Band(Count.Skulls), squidLine = Band(Count.Squids) };
    }

    private Report? Best => _pace == null ? null : _reports.GetValueOrDefault(_pace.Key);

    /// <summary>
    /// Finds the best run from before your best run. The leaderboard's copy of a run is a second replay
    /// of the same run, so a run is never held up against its own copy.
    /// </summary>
    /// <param name="best">Your best run.</param>
    /// <param name="all">Every run read so far.</param>
    /// <returns>The run it beat, or null without one, and the ids the best run goes by.</returns>
    public static (Report? Previous, String[] Ids) Beaten(Report best, IEnumerable<Report> all)
    {
        Report[] normal = [.. all.Where(run => run.Arena == "normal")];
        // The copy doesn't hold the exact end, so the last moment can differ.
        Report[] same = [.. normal.Where(run => run.Id == best.Id || (run.Record != best.Record && Math.Abs(run.Seconds - best.Seconds) < 1.5 && Math.Abs(run.Gems - best.Gems) <= 2))];
        DateTime played = same.Append(best).Min(run => run.Ended);
        return (normal.Except(same).Where(run => run.Ended < played).MaxBy(run => run.Seconds), [.. same.Select(run => run.Id)]);
    }

    // A run for its own line in the graphs. It can be too old to be among the runs on the page.
    private static Object? Lines(Report? run, String[] ids)
    {
        return run == null ? null : new { run.Id, ids, run.Seconds, run.Record, run.Step, run.GemLine, run.HomingLine, run.SkullLine };
    }

    // The page is opened straight from disk, so the numbers are handed over as a script.
    private void Write()
    {
        Report[] all = [.. _reports.Values.OrderByDescending(r => r.Ended).Take(Remember)];
        Report? best = Best;
        (Report? previous, String[] ids) = best == null ? (null, []) : Beaten(best, _reports.Values);
        string text = "coach(" + JsonSerializer.Serialize(new { written = DateTime.Now, columns = Coach.Columns, records = Bands(all), best = Lines(best, ids), previous = Lines(previous, []), runs = all }, Web) + ")";
        try { File.WriteAllText(Page + ".new", text); File.Move(Page + ".new", Page, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not write the coach page. " + e.Message); }
    }
}
