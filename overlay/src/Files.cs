using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace ShotgunOverlay;

public sealed class Settings
{
    private static readonly string At = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public bool ShrinkingGreen { get; set; } = true;   // the shotgun gets harder
    public bool HidingBar { get; set; } = true;        // the homing gauge gets harder
    public bool Blind { get; set; }
    public int Level { get; set; } = 1;
    public string HomingNumbers { get; set; } = ShotgunOverlay.HomingNumbers.CST_USUAL;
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

// Swaps the arena the game loads. It reads mods/survival each time a run starts, so this works
// while the game is open. Without that file the game plays its normal arena.
public static class Arenas
{
    public static readonly (string File, string Name)[] All = [("shotgun", "Shotgun practice, no enemies"), ("homing", "Homing release gauge, level 4"), ("gigapedes", "Gigapede scrapes, level 4"), (SpeedTest.CST_ARENA, "Sensitivity test")];
    private const string Normal = "569fea";
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "arenas");
    private static readonly Dictionary<string, string> Known = All.Where(a => File.Exists(Path.Combine(Folder, a.File)))
        .ToDictionary(a => Hash(File.ReadAllBytes(Path.Combine(Folder, a.File))), a => a.File);

    private static string Hash(byte[] arena) => Convert.ToHexStringLower(MD5.HashData(arena));

    public static string NameOf(byte[] arena) => NameOfHash(Hash(arena));

    public static string NameOfHash(string hash) => hash.StartsWith(Normal) ? "normal" : Known.GetValueOrDefault(hash, "custom");

    private static string Slot(Settings settings) => Path.Combine(settings.GameFolder, "mods", "survival");

    // What a run started now would load. "normal" when nothing is installed.
    public static string Current(Settings settings)
    {
        try { return File.Exists(Slot(settings)) ? NameOf(File.ReadAllBytes(Slot(settings))) : "normal"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "custom"; }
    }

    public static bool Use(Settings settings, string arena)
    {
        string slot = Slot(settings);
        try
        {
            // Somebody else's arena is kept, not thrown away.
            if (Current(settings) == "custom" && File.Exists(slot)) File.Copy(slot, slot + "-before-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            if (arena == "normal")
            {
                if (File.Exists(slot)) File.Delete(slot);
                return true;
            }
            // Not every install comes with a mods folder.
            Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
            File.Copy(Path.Combine(Folder, arena), slot, true);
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

    public void Start() => new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

    public void Add(byte[] replay) => _work.Add(replay);

    // The game saves normal runs by itself, so look there too.
    public void LookForSaved() { if (_work.Count == 0) _work.Add(null); }

    // Writes the page again without a new run.
    public void Refresh() => _work.Add([]);

    private void Work()
    {
        try { Directory.CreateDirectory(Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not make the runs folder"); }
        foreach (string file in Files(Folder).OrderByDescending(File.GetLastWriteTimeUtc).Take(Remember)) Study(Load(file), false, false, File.GetLastWriteTime(file));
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
            Report report = Coach.Study(run, arena, run.Player != null ? read ?? DateTime.Now : null);
            _reports[run.Key] = report;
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
        string text = "coach(" + JsonSerializer.Serialize(new { written = DateTime.Now, columns = Coach.Columns, records = Bands(all), runs = all, speed = Test?.ForPage() }, Web) + ")";
        try { File.WriteAllText(Page + ".new", text); File.Move(Page + ".new", Page, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke("could not write the coach page. " + e.Message); }
    }
}
