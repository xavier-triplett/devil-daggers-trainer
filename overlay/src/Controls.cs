// Everything you can change from outside the game. The window and the menu by the clock both come
// through here, so they always do the same thing and show the same state.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace ShotgunOverlay;

/// <summary>
/// How a change went, in words for the player.
/// </summary>
public sealed record Outcome(Boolean Worked, String Text);

/// <summary>
/// The changes you can make and the state they leave things in.
/// </summary>
public sealed class Controls
{
    // Going through Steam starts Steam too when it's closed, and keeps the achievements working.
    private const String CST_GAME_LINK = "steam://rungameid/422970";

    private readonly Settings _settings;
    private readonly Runs _runs;
    private readonly Tracker _tracker;
    private readonly HomingTracker _homing;

    public Func<Game?> Game = () => null;
    public Action<String>? Log;
    public Action<String> OpenLink = link => Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });

    /// <summary>
    /// Connects the parts that can be changed.
    /// </summary>
    /// <param name="settings">The saved choices.</param>
    /// <param name="test">The sensitivity test.</param>
    /// <param name="runs">The finished runs and the coach page.</param>
    /// <param name="tracker">The shotgun bar.</param>
    /// <param name="homing">The homing gauge.</param>
    public Controls(Settings settings, SpeedTest test, Runs runs, Tracker tracker, HomingTracker homing)
    {
        _settings = settings;
        Test = test;
        _runs = runs;
        _tracker = tracker;
        _homing = homing;
    }

    public SpeedTest Test { get; }
    public String Arena => Arenas.Current(_settings);
    public Boolean GameOpen => Game() != null;
    public String Numbers => _settings.HomingNumbers;

    /// <summary>
    /// Whether the game is stretched over the screen when it runs in a window. It isn't saved, because
    /// a game window that changes by itself the next day would be a surprise.
    /// </summary>
    public Boolean Fill { get; set; }

    /// <summary>
    /// The arena of the run you are in.
    /// </summary>
    /// <returns>Its name, or null when you aren't in a run.</returns>
    public String? ArenaInPlay()
    {
        Game? game = Game();
        return game == null || !game.InRun ? null : game.Arena;
    }

    /// <summary>
    /// Whether the shotgun's green shrinks and then disappears as you get better.
    /// </summary>
    public Boolean ShotgunHarder
    {
        get => _settings.ShrinkingGreen;
        set
        {
            _settings.ShrinkingGreen = value;
            _tracker.Shrinks = value;
            if (value)
            {
                _tracker.Level = 1;
            }
            _tracker.Refresh();
            Save();
        }
    }

    /// <summary>
    /// Whether the homing bar disappears as you get better.
    /// </summary>
    public Boolean HomingHarder
    {
        get => _settings.HidingBar;
        set
        {
            _settings.HidingBar = value;
            _homing.Hides = value;
            _homing.Refresh();
            Save();
        }
    }

    /// <summary>
    /// Whether both bars stay hidden the whole time.
    /// </summary>
    public Boolean Blind
    {
        get => _settings.Blind;
        set
        {
            _settings.Blind = value;
            _tracker.Blind = value;
            _homing.Blind = value;
            _tracker.Refresh();
            _homing.Refresh();
            Save();
        }
    }

    /// <summary>
    /// Installs an arena for the next run.
    /// </summary>
    /// <param name="arena">The arena's file name, or "normal" for the game's own.</param>
    /// <returns>How it went.</returns>
    public Outcome Pick(String arena)
    {
        if (!_settings.FindGame())
        {
            Log?.Invoke("could not find the game's folder");
            return new Outcome(Worked: false, "Couldn't find Devil Daggers. Open the game once and try again.");
        }
        Boolean worked = Arenas.Use(_settings, arena);
        if (!worked)
        {
            Log?.Invoke($"could not switch to the {arena} arena");
            return new Outcome(Worked: false, "Couldn't switch the arena. Try again in a moment.");
        }
        Log?.Invoke($"switched to the {arena} arena");
        return new Outcome(Worked: true, "Ready. Restart your run to play it.");
    }

    /// <summary>
    /// Starts the sensitivity test, carries on with it, or adds rounds when it is finished.
    /// </summary>
    /// <param name="over">Whether to throw away the rounds so far.</param>
    /// <returns>How it went.</returns>
    public Outcome FindSpeed(Boolean over)
    {
        String before = Arena;
        Boolean begun = Test.Begin(before, over);
        if (!begun)
        {
            return new Outcome(Worked: false, "Couldn't read your look speed. Start the game once and try again.");
        }
        Outcome picked = Pick(SpeedTest.CST_ARENA);
        if (!picked.Worked)
        {
            return picked;
        }
        _runs.Refresh();
        return new Outcome(Worked: true, "Sensitivity test ready. Restart your run, leave the four Squids alone and kill every skull.");
    }

    /// <summary>
    /// Makes the best speed from the test your own.
    /// </summary>
    /// <returns>How it went.</returns>
    public Outcome UseBestSpeed()
    {
        Estimate? best = Test.Best();
        if (best == null)
        {
            Log?.Invoke("did not set the look speed because the test has no result yet");
            return new Outcome(Worked: false, "The test needs more rounds first.");
        }
        Single speed = MathF.Round((Single)best.Best, 3);
        Game? game = Game();
        Boolean set = game == null ? Test.Use(game: null, speed) : game.UseSpeed(speed);
        if (!set)
        {
            return new Outcome(Worked: false, "Couldn't set your look speed. End your run and try again.");
        }
        return new Outcome(Worked: true, $"Your look speed is now {speed:0.000}.");
    }

    /// <summary>
    /// Changes the numbers the homing gauge asks for. Text without a usable number in it changes nothing.
    /// </summary>
    /// <param name="text">A number, a range or a list.</param>
    public void AskFor(String text)
    {
        HomingNumbers? wanted = HomingNumbers.Parse(text);
        if (wanted == null || wanted.Text == _settings.HomingNumbers)
        {
            return;
        }
        _settings.HomingNumbers = wanted.Text;
        _homing.Use(wanted);
        Save();
    }

    /// <summary>
    /// Saves the choices.
    /// </summary>
    public void Save()
    {
        _settings.Level = _tracker.Level;
        _settings.Save();
    }

    /// <summary>
    /// Starts the game through Steam.
    /// </summary>
    /// <returns>How it went.</returns>
    public Outcome StartGame()
    {
        if (GameOpen)
        {
            return new Outcome(Worked: true, "Devil Daggers is already open.");
        }
        try
        {
            OpenLink(CST_GAME_LINK);
        }
        catch (Win32Exception e)
        {
            Log?.Invoke("could not start the game. " + e.Message);
            return new Outcome(Worked: false, "Couldn't reach Steam. Start the game yourself this time.");
        }
        Log?.Invoke("asked Steam to start the game");
        return new Outcome(Worked: true, "Devil Daggers is starting.");
    }

    /// <summary>
    /// Opens the coach page in the browser.
    /// </summary>
    /// <returns>How it went.</returns>
    public Outcome OpenCoach()
    {
        String page = Path.Combine(AppContext.BaseDirectory, "coach.html");
        if (!File.Exists(page))
        {
            Log?.Invoke("could not open the coach because coach.html is missing");
            return new Outcome(Worked: false, "The coach page is missing from the overlay's folder.");
        }
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
        }
        catch (Win32Exception e)
        {
            Log?.Invoke("could not open the coach. " + e.Message);
            return new Outcome(Worked: false, "Couldn't open the coach in your browser.");
        }
        return new Outcome(Worked: true, "The coach is open in your browser.");
    }
}
