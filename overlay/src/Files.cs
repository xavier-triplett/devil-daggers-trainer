using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace DevilDaggersTrainer;

public sealed class Settings
{
    private static readonly string At = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public bool ShrinkingGreen { get; set; } = true;   // the shotgun gets harder
    public bool HidingBar { get; set; } = true;        // the homing gauge gets harder
    public bool Blind { get; set; }
    public int Level { get; set; } = 1;
    public string HomingNumbers { get; set; } = DevilDaggersTrainer.HomingNumbers.CST_USUAL;
    public int StartAt { get; set; } = 400;            // the late start
    public int StartHoming { get; set; } = 100;        // below 0 for as much as the record runs have
    public bool LeviathanUp { get; set; } = true;
    public bool BestDeath { get; set; }                // replays your best run's death, not your last run's
    public Boolean AgainstBest { get; set; } = true;   // gems and homing against your best run, by the game's gem counter
    public List<MadeArena> Made { get; set; } = [];    // the latest arenas made here, so they are known again next time
    public string GameFolder { get; set; } = @"C:\Program Files (x86)\Steam\steamapps\common\devildaggers";

    public static Settings Load()
    {
        try
        {
            Settings read = JsonSerializer.Deserialize<Settings>(File.ReadAllText(At)) ?? new();
            // The last level has no bar. Start with one, so a new session never opens without it by surprise.
            read.Level = Math.Clamp(read.Level, 1, Tracker.TopLevel - 1);
            return read;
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

// An arena made here for a late start. The goal is the second you died at, or 0 without one.
public sealed record MadeArena(string Hash, string Name, double Goal);

// Swaps the arena the game loads. It reads mods/survival each time a run starts, so this works
// while the game is open. Without that file the game plays its normal arena.
public static class Arenas
{
    public static readonly (string File, string Name)[] All = [("shotgun", "Shotgun practice, no enemies"), ("homing", "Homing release gauge, level 4"), ("gigapedes", "Gigapede scrapes, level 4"), ("spiders", "Spider shotgun, level 3"), (SpeedTest.CST_ARENA, "Sensitivity test")];
    public const string Late = "late", Death = "death";
    private const string Normal = "569fea";
    private const int MadeToKeep = 50;
    private static readonly ConcurrentDictionary<string, MadeArena> Made = [];
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "arenas");
    private static readonly Dictionary<string, string> Known = All.Where(a => File.Exists(Path.Combine(Folder, a.File)))
        .ToDictionary(a => Hash(File.ReadAllBytes(Path.Combine(Folder, a.File))), a => a.File);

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

    // Whether the run in play started in exactly what is installed. A late start can change and keep its name.
    public static bool IsLatest(Settings settings, string? hash) => hash == null || settings.Made.LastOrDefault(m => m.Name == NameOfHash(hash)) is not { } made || made.Hash == hash;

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

    public static bool Use(Settings settings, string arena) =>
        Install(settings, arena == "normal" ? null : slot => File.Copy(Path.Combine(Folder, arena), slot, true));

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
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "runs"), Page = Path.Combine(AppContext.BaseDirectory, "coach-data.js");
    private static readonly string GameSaves = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevilDaggers", "temp");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Default };

    private readonly BlockingCollection<byte[]?> _work = [];
    private readonly Dictionary<string, Report> _reports = [];
    private readonly HashSet<string> _readFiles = [];

    public Action<string>? Log;
    public Action<Report>? Studied;     // only for runs that just ended
    public Action<Card>? Tested;        // after a run of the sensitivity test
    public SpeedTest? Test;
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

    // Writes the page again without a new run.
    public void Refresh() => _work.Add([]);

    private void Work()
    {
        try { Directory.CreateDirectory(Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not make the runs folder"); }
        // The longest run is always read, however old it is, because its death can be replayed.
        string[] kept = [.. Files(Folder).OrderByDescending(File.GetLastWriteTimeUtc)];
        foreach (string file in kept.Take(Remember).Union(kept.OrderByDescending(Length).Take(1))) Study(Load(file), false, false, File.GetLastWriteTime(file));
        foreach (string file in Files(GameSaves)) { _readFiles.Add(file); Study(Load(file), true, false); }
        Write();
        foreach (byte[]? replay in _work.GetConsumingEnumerable())
        {
            if (replay != null) { if (replay.Length == 0 || Study(replay, true, true)) Write(); continue; }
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
            // The look speed changes all the time in the sensitivity test, so the coach has nothing to say about it.
            if (arena == SpeedTest.CST_ARENA)
            {
                if (!justEnded || Test?.Take(run) is not { } card) return false;
                Tested?.Invoke(card);
                return true;
            }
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

    // The page is opened straight from disk, so the numbers are handed over as a script.
    private void Write()
    {
        Report[] all = [.. _reports.Values.OrderByDescending(r => r.Ended).Take(Remember)];
        string text = "coach(" + JsonSerializer.Serialize(new { written = DateTime.Now, columns = Coach.Columns, records = Bands(all), runs = all, speed = Features.CST_SKULL_ARENA ? Test?.ForPage() : null, skullArena = Features.CST_SKULL_ARENA }, Web) + ")";
        try { File.WriteAllText(Page + ".new", text); File.Move(Page + ".new", Page, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not write the coach page. " + e.Message); }
    }
}
