// Starts the trainer and follows the game. The windows are in App and ControlWindow.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Avalonia;

namespace DevilDaggersTrainer;

/// <summary>
/// The parts that live as long as the trainer.
/// </summary>
public static class Program
{
    private const Double CST_CARD_MS = 15000;
    private static readonly Lock LogLock = new();
    private static readonly AutoResetEvent AskAgain = new(false);
    private static StreamWriter? _log;
    private static volatile Game? _game;
    private static volatile Card? _card;
    private static volatile Boolean _refused;
    private static Double _cardUntil;

    public static readonly Tracker Tracker = new();
    public static readonly HomingTracker Homing = new();
    public static readonly Runs Runs = new();
    public static readonly Settings Settings = Settings.Load();
    public static readonly Controls Controls = new(Settings, Runs, Tracker, Homing) { Game = () => _game, Log = Write };

    public static Game? Game => _game;
    public static Card? Card { get => _card; set => _card = value; }
    public static Double CardUntil => Volatile.Read(ref _cardUntil);

    /// <summary>
    /// Whether the game is open but macOS didn't let the trainer read it.
    /// </summary>
    public static Boolean Refused => _refused;

    /// <summary>
    /// Runs the trainer until it is told to quit.
    /// </summary>
    /// <param name="args">Not used.</param>
    [STAThread]
    public static void Main(String[] args)
    {
        // Opening the app twice already brings up the first one. This is for starting its program directly.
        using Mutex single = new(true, "DevilDaggersTrainer", out Boolean first);
        if (!first)
        {
            return;
        }
        try
        {
            Places.Prepare();
            _log = new StreamWriter(Path.Combine(Places.Data, "last-session.log")) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Write("could not prepare the trainer's folder. " + e.Message);
        }
        Write("overlay started");
        Mac.StayPunctual();
        Arenas.Remember(Settings);
        if (!Settings.FindGame())
        {
            Write("could not find the game's folder yet");
        }
        else if (!Arenas.RenewGigapedes(Settings))
        {
            Write("could not update the Gigapedes");
        }
        Tracker.Log = Homing.Log = Runs.Log = Write;
        Tracker.Blind = Homing.Blind = Settings.Blind;
        Tracker.Refresh();
        Homing.Hides = Settings.HidingBar;
        Homing.Refresh();
        if (HomingNumbers.Parse(Settings.HomingNumbers) is { } saved)
        {
            Homing.Use(saved);
        }
        Runs.Studied = report =>
        {
            Volatile.Write(ref _cardUntil, Game.Now + CST_CARD_MS);
            _card = new Card(report.Fix.Title, report.Fix.Text);
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Sets up the interface library. The trainer lives in the menu bar and not in the Dock, because macOS only lets
    /// such programs show something above another one's full screen.
    /// </summary>
    /// <returns>What to start.</returns>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().With(new MacOSPlatformOptions { ShowInDock = false });

    /// <summary>
    /// Starts following the game and reading finished runs.
    /// </summary>
    public static void StartReading()
    {
        new Thread(Watch) { IsBackground = true }.Start();
        Runs.Start();
    }

    /// <summary>
    /// Asks macOS once more for access to the game.
    /// </summary>
    public static void AskForAccess() => AskAgain.Set();

    // Waits for the game and follows it. Goes back to waiting when the game closes,
    // so the trainer can be left open between launches.
    private static void Watch()
    {
        const Int32 CST_WAITING_MS = 2000, CST_TROUBLE_MS = 1000, CST_LOOKS = 500, CST_LONG_WAIT_MS = 20;
        Mac.RunFirst();
        while (true)
        {
            Process[] all = Process.GetProcessesByName(Places.CST_GAME_PROCESS);
            if (all.Length == 0)
            {
                Thread.Sleep(CST_WAITING_MS);
                continue;
            }
            try
            {
                using Game game = new(all[0], Tracker) { Log = Write, Finished = Runs.Add, Homing = Homing, LateShotgun = () => Settings.LateShotgun };
                using LiveCoach live = new(game) { Log = Write };
                Write("found the game");
                _game = game;
                while (!game.Process.HasExited)
                {
                    // Checking for the end is slow, so only do it now and then.
                    for (Int32 i = 0; i < CST_LOOKS; i++)
                    {
                        Double wait = game.Poll();
                        Mac.Wait(wait);
                        if (wait >= CST_LONG_WAIT_MS)
                        {
                            i += (Int32)wait;
                        }
                    }
                }
                Write($"game closed, waiting for it to open again. {Tracker.Misreads} result(s) so far the timing model did not expect");
            }
            catch (NoAccessException e)
            {
                Write(e.Message);
                WaitForAnswer(all[0]);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Write("could not read the game, trying again. " + e.Message);
                Thread.Sleep(CST_TROUBLE_MS);
            }
            finally
            {
                _game = null;
                Tracker.NewRun();
                Homing.NewRun();
            }
        }
    }

    /// <summary>
    /// Waits until the player asks for access again or the game closes. Trying by itself would bring up
    /// the password window over and over.
    /// </summary>
    /// <param name="process">The game.</param>
    private static void WaitForAnswer(Process process)
    {
        const Int32 CST_LOOK_MS = 1000;
        AskAgain.Reset();
        _refused = true;
        Boolean asked = false;
        while (!asked && !process.HasExited)
        {
            asked = AskAgain.WaitOne(CST_LOOK_MS);
        }
        _refused = false;
    }

    private static void Write(String line)
    {
        lock (LogLock)
        {
            _log?.WriteLine($"{DateTime.Now:HH.mm.ss.fff}  {line}");
        }
    }
}
