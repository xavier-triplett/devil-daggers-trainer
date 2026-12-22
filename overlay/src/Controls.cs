// Everything you can change from outside the game. The window and the menu by the clock both come
// through here, so they always do the same thing and show the same state.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace DevilDaggersTrainer;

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
    private Byte[]? _game;   // the game's own arena, once it has been read

    public Func<Game?> Game = () => null;
    public Action<String>? Log;
    public Action<String> OpenLink = link => Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });

    /// <summary>
    /// Connects the parts that can be changed.
    /// </summary>
    /// <param name="settings">The saved choices.</param>
    /// <param name="runs">The finished runs and the coach page.</param>
    /// <param name="tracker">The shotgun bar.</param>
    /// <param name="homing">The homing gauge.</param>
    public Controls(Settings settings, Runs runs, Tracker tracker, HomingTracker homing)
    {
        _settings = settings;
        _runs = runs;
        _tracker = tracker;
        _homing = homing;
    }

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
    /// Whether your run started in exactly what is installed now.
    /// </summary>
    public Boolean UpToDate => Arenas.IsLatest(_settings, Game()?.ArenaHash);

    public Int32 StartAt => _settings.StartAt;

    /// <summary>
    /// The homing to start with, below 0 for the hand and homing of your best run. Without a best run it is the usual number.
    /// </summary>
    public Int32 StartHoming => _settings.StartHoming < 0 && BestPace == null ? new Settings().StartHoming : _settings.StartHoming;

    public Boolean LeviathanUp => _settings.LeviathanUp;

    /// <summary>
    /// What a late start gives you, or null when the game's own arena can't be read.
    /// </summary>
    public Gear? LateGear
    {
        get
        {
            _game ??= Arenas.FromGame(_settings);
            return _game == null ? null : GearFor(_game);
        }
    }

    /// <summary>
    /// Whether a late start gives you what your best run had, and not the hand without farming.
    /// </summary>
    public Boolean OnBestPace => StartHoming < 0;

    /// <summary>
    /// Whether there is homing to choose, which the first two hands don't have.
    /// </summary>
    public Boolean HasHomingChoice
    {
        get
        {
            _game ??= Arenas.FromGame(_settings);
            return _game == null || LateStart.GearWithoutFarming(_game, StartAt, homing: 0).Hand > 2;
        }
    }

    private Gear GearFor(Byte[] game)
    {
        return OnBestPace && BestPace is { } best ? best.GearAt(StartAt) : LateStart.GearWithoutFarming(game, StartAt, StartHoming);
    }

    /// <summary>
    /// Whether to go back to your best run's death. Without one to choose from it is whichever there is.
    /// </summary>
    public Boolean BestDeath => _runs.LastDeath == null || (_settings.BestDeath && _runs.BestDeath != null);

    public DeathPoint? LastRunDeath => _runs.LastDeath;
    public DeathPoint? BestRunDeath => _runs.BestDeath;
    public DeathPoint? Death => BestDeath ? _runs.BestDeath : _runs.LastDeath;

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
    /// Whether runs of the normal game show how many gems and homing you are ahead of your best run,
    /// next to the game's gem counter.
    /// </summary>
    public Boolean AgainstBest
    {
        get => _settings.AgainstBest;
        set
        {
            _settings.AgainstBest = value;
            Save();
        }
    }

    /// <summary>
    /// Whether late starts show how many gems you have lost, next to the game's gem counter.
    /// </summary>
    public Boolean LateLost
    {
        get => _settings.LateLost;
        set
        {
            _settings.LateLost = value;
            Save();
        }
    }

    /// <summary>
    /// The run the normal game is held up against, or null until there is one.
    /// </summary>
    public Pace? BestPace => _runs.BestPace;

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
        if (arena == Arenas.Late || arena == Arenas.Death)
        {
            return PickMade(arena);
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
    /// Makes and installs a late start or the moments before a death.
    /// </summary>
    /// <param name="arena">Which of the two.</param>
    /// <returns>How it went.</returns>
    private Outcome PickMade(String arena)
    {
        Byte[]? game = Arenas.FromGame(_settings);
        if (game == null)
        {
            Log?.Invoke("the game's own arena is missing or different");
            return new Outcome(Worked: false, "Couldn't read the game's own arena. Check the game's files in Steam and try again.");
        }
        DeathPoint? death = arena == Arenas.Death ? Death : null;
        if (arena == Arenas.Death && death == null)
        {
            return new Outcome(Worked: false, "No death to go back to yet. Play the normal game for at least a minute first.");
        }
        Byte[] made;
        if (death == null)
        {
            made = LateStart.Build(game, StartAt, GearFor(game), LateStart.StillUp(game, StartAt, LeviathanUp));
        }
        else
        {
            made = LateStart.Build(game, death.From, death.Gear, death.Back);
        }
        Boolean worked = Arenas.UseMade(_settings, arena, made, death?.At ?? 0);
        if (!worked)
        {
            Log?.Invoke($"could not switch to the {arena} arena");
            return new Outcome(Worked: false, "Couldn't switch the arena. Try again in a moment.");
        }
        Log?.Invoke($"switched to the {arena} arena, starting at {death?.From ?? StartAt}");
        return new Outcome(Worked: true, "Ready. Restart your run to play it.");
    }

    /// <summary>
    /// Changes the late start, and makes it again when it is the one installed.
    /// </summary>
    /// <param name="at">The second to start at.</param>
    /// <param name="homing">The homing to start with, below 0 for the hand and homing of your best run.</param>
    /// <param name="leviathan">Whether the Leviathan is still alive.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeLateStart(Int32 at, Int32 homing, Boolean leviathan)
    {
        const Int32 CST_MOST_HOMING = 9999;
        _settings.StartAt = Math.Clamp(at, 0, LateStart.CST_LATEST);
        _settings.StartHoming = Math.Clamp(homing, -1, CST_MOST_HOMING);
        _settings.LeviathanUp = leviathan;
        Save();
        return MakeAgain(Arenas.Late);
    }

    /// <summary>
    /// The hand for the Gigapede scrapes, level 3 or 4.
    /// </summary>
    public Int32 GigapedeHand => _settings.GigapedeHand == 3 ? 3 : 4;

    /// <summary>
    /// Changes the hand for the Gigapede scrapes, and installs them again when they are the ones in use.
    /// </summary>
    /// <param name="hand">Level 3 or 4.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeGigapedeHand(Int32 hand)
    {
        _settings.GigapedeHand = hand;
        Save();
        return MakeAgain(Arenas.Gigapedes);
    }

    /// <summary>
    /// Changes which death to go back to, and makes it again when it is the one installed.
    /// </summary>
    /// <param name="best">Whether it is your best run's.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeDeath(Boolean best)
    {
        _settings.BestDeath = best;
        Save();
        return MakeAgain(Arenas.Death);
    }

    private Outcome MakeAgain(String arena)
    {
        return Arena == arena ? Pick(arena) : new Outcome(Worked: true, "");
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
