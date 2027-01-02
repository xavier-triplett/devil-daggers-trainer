// Everything you can change from outside the game. The window and the menu by the clock both come
// through here, so they always do the same thing and show the same state.
using System;
using System.Collections.Generic;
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
    /// Values of <see cref="StartHoming"/> that aren't a number of homing. The first is what your best run had,
    /// the second what the gems without farming and the farmed ones add up to.
    /// </summary>
    public const Int32 CST_LIKE_BEST = -1, CST_FROM_GEMS = -2;

    /// <summary>
    /// The homing to start with, or one of the two choices below 0. Without a best run it can't be that one.
    /// </summary>
    public Int32 StartHoming => _settings.StartHoming == CST_LIKE_BEST && BestPace == null ? CST_FROM_GEMS : _settings.StartHoming;

    /// <summary>
    /// The gems farmed by the late start, 0 when something else decides what you hold.
    /// </summary>
    public Int32 StartFarmed => StartHoming == CST_FROM_GEMS ? _settings.StartFarmed : 0;

    public Boolean LeviathanUp => _settings.LeviathanBack;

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
    /// What a late start gives you without farming, or null when the game's own arena can't be read.
    /// </summary>
    public Gear? NoFarmGear
    {
        get
        {
            _game ??= Arenas.FromGame(_settings);
            return _game == null ? null : LateStart.GearWithFarming(_game, StartAt, farmed: 0);
        }
    }

    /// <summary>
    /// Whether a late start gives you what your best run had.
    /// </summary>
    public Boolean OnBestPace => StartHoming == CST_LIKE_BEST;

    /// <summary>
    /// Whether there is homing to choose, which the first two hands don't have.
    /// </summary>
    public Boolean HasHomingChoice => NoFarmGear is not { Hand: <= 2 };

    private Gear GearFor(Byte[] game)
    {
        if (OnBestPace && BestPace is { } best)
        {
            return best.GearAt(StartAt);
        }
        return StartHoming < 0 ? LateStart.GearWithFarming(game, StartAt, StartFarmed) : LateStart.GearWithoutFarming(game, StartAt, StartHoming);
    }

    /// <summary>
    /// Whether to go back to your best run's death. Without one to choose from it is whichever there is.
    /// </summary>
    public Boolean BestDeath => _runs.LastDeath == null || (_settings.BestDeath && _runs.BestDeath != null);

    public DeathPoint? LastRunDeath => _runs.LastDeath;
    public DeathPoint? BestRunDeath => _runs.BestDeath;
    public DeathPoint? Death => BestDeath ? _runs.BestDeath : _runs.LastDeath;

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
    /// Whether runs of the normal game show the gems lost, eaten and farmed, next to the game's gem counter.
    /// </summary>
    public Boolean NormalCounts
    {
        get => _settings.NormalCounts ?? true;
        set
        {
            _settings.NormalCounts = value;
            Save();
        }
    }

    /// <summary>
    /// Whether late starts show how many gems you have lost and spiders have eaten, next to the game's gem counter.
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
    /// Whether late starts show the shotgun bar. It can change in the middle of a run.
    /// </summary>
    public Boolean LateShotgun
    {
        get => _settings.LateShotgun;
        set
        {
            _settings.LateShotgun = value;
            Save();
        }
    }

    /// <summary>
    /// Whether an arena shows the shotgun bar.
    /// </summary>
    /// <param name="arena">The arena's name.</param>
    /// <returns>True for shotgun practice, and for a late start when you asked for it.</returns>
    public Boolean HasShotgunBar(String arena)
    {
        return arena == "shotgun" || (arena == Arenas.Late && LateShotgun);
    }

    /// <summary>
    /// The run the normal game is held up against, or null until there is one.
    /// </summary>
    public Pace? BestPace => _runs.BestPace;

    /// <summary>
    /// How far the run in play is ahead of your best, to show next to the game's gem counter while the game shows that counter.
    /// A late start gives just the gems lost and eaten, because it doesn't begin where your best run did.
    /// </summary>
    /// <param name="game">The game, or null while it is closed.</param>
    /// <returns>The gap, or null when there is nothing to show.</returns>
    public Gap? GapIn(Game? game)
    {
        Haul? haul = game?.Haul;
        if (game == null || haul == null || !game.GemCounterShown)
        {
            return null;
        }
        FarmCount? farm = game.Farm;
        return GapFor(game.Arena, haul, farm != null && farm.Time <= haul.Time ? farm.Kills : null);
    }

    /// <summary>
    /// The comparison and the counts each have their own switch in the normal game.
    /// The live counts can continue past the end of the best run, or before there is one.
    /// </summary>
    public Gap? GapFor(String arena, Haul haul, Int32? farmed)
    {
        if (arena == Arenas.Late)
        {
            return LateLost ? new Gap(Gems: null, Homing: 0, HasHoming: false, haul.Lost, haul.Eaten) : null;
        }
        if (arena != "normal")
        {
            return null;
        }
        Gap? gap = AgainstBest ? BestPace?.Against(haul) : null;
        if (!NormalCounts)
        {
            return gap == null ? null : gap with { Lost = null, Eaten = 0 };
        }
        return gap == null ? new Gap(Gems: null, Homing: 0, HasHoming: false, haul.Lost, haul.Eaten, farmed) : gap with { Farmed = farmed };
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
            made = LateStart.Build(game, StartAt, GearFor(game), LeviathanUp ? LateStart.Leviathan(game, StartAt) : [], hasFirst: false);
        }
        else
        {
            made = LateStart.Build(game, death.From, death.Gear, death.Back, hasFirst: true);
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
    /// <param name="homing">The homing to start with, or one of the choices below 0.</param>
    /// <param name="leviathan">Whether the Leviathan is still alive.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeLateStart(Int32 at, Int32 homing, Boolean leviathan)
    {
        const Int32 CST_MOST_HOMING = 9999;
        _settings.StartAt = Math.Clamp(at, 0, LateStart.CST_LATEST);
        _settings.StartHoming = Math.Clamp(homing, CST_FROM_GEMS, CST_MOST_HOMING);
        _settings.LeviathanBack = leviathan;
        Save();
        return MakeAgain(Arenas.Late);
    }

    /// <summary>
    /// Starts late with the gems you would have by then plus some farmed ones.
    /// </summary>
    /// <param name="farmed">The gems farmed, 0 for no farming.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeFarmed(Int32 farmed)
    {
        const Int32 CST_MOST_FARMED = 999;
        _settings.StartFarmed = Math.Clamp(farmed, 0, CST_MOST_FARMED);
        return ChangeLateStart(StartAt, CST_FROM_GEMS, LeviathanUp);
    }

    /// <summary>
    /// The late starts you saved, in the order you saved them.
    /// </summary>
    public IReadOnlyList<SavedStart> SavedStarts => _settings.SavedStarts;

    /// <summary>
    /// Whether a saved start is the one set now.
    /// </summary>
    /// <param name="start">The saved start.</param>
    /// <returns>True when everything about it matches.</returns>
    public Boolean IsSet(SavedStart start)
    {
        return start == Now(start.Name);
    }

    private SavedStart Now(String name)
    {
        // The switch isn't there before the Leviathan has come in, so it doesn't count then.
        return new SavedStart(name, StartAt, StartHoming, StartFarmed, LeviathanUp && StartAt > LateStart.CST_LEVIATHAN_AT);
    }

    /// <summary>
    /// Saves the late start as it is set now. One with the same name is replaced.
    /// </summary>
    /// <param name="name">What to call it. Left empty, it is named after what is in it.</param>
    public void SaveStart(String name)
    {
        String called = name.Trim();
        if (called == "")
        {
            called = StartHoming switch
            {
                CST_LIKE_BEST => $"{StartAt}, my best run",
                CST_FROM_GEMS => StartFarmed > 0 ? $"{StartAt}, {StartFarmed} farmed" : $"{StartAt}, no farming",
                _ => $"{StartAt}, {StartHoming} homing",
            };
        }
        SavedStart start = Now(called);
        Int32 same = _settings.SavedStarts.FindIndex(saved => String.Equals(saved.Name, called, StringComparison.OrdinalIgnoreCase));
        if (same < 0)
        {
            _settings.SavedStarts.Add(start);
        }
        else
        {
            _settings.SavedStarts[same] = start;
        }
        Save();
    }

    /// <summary>
    /// Goes to a saved start.
    /// </summary>
    /// <param name="start">The saved start.</param>
    /// <returns>How it went.</returns>
    public Outcome UseStart(SavedStart start)
    {
        if (start.Homing == CST_FROM_GEMS)
        {
            _settings.StartFarmed = start.Farmed;
        }
        return ChangeLateStart(start.At, start.Homing, start.Leviathan);
    }

    /// <summary>
    /// Removes a saved start. The late start itself stays as it is set.
    /// </summary>
    /// <param name="start">The saved start.</param>
    public void ForgetStart(SavedStart start)
    {
        _settings.SavedStarts.Remove(start);
        Save();
    }

    /// <summary>
    /// The hand for the Gigapede scrapes, level 3 or 4. It stays that way the whole run.
    /// </summary>
    public Int32 GigapedeHand => _settings.GigapedeLevel == 4 ? 4 : 3;

    /// <summary>
    /// How many Gigapedes come in together.
    /// </summary>
    public Int32 GigapedesAtOnce => _settings.GigapedesAtOnce;

    /// <summary>
    /// The seconds from one wave of Gigapedes to the next.
    /// </summary>
    public Int32 GigapedeGap => _settings.GigapedeGap;

    /// <summary>
    /// The Gigapede scrapes in a few words.
    /// </summary>
    public String GigapedeText
    {
        get
        {
            String apart = GigapedeGap == 1 ? "second" : $"{GigapedeGap} seconds";
            return GigapedesAtOnce == 1 ? $"Level {GigapedeHand} hand. A new Gigapede every {apart}." : $"Level {GigapedeHand} hand. {GigapedesAtOnce} Gigapedes every {apart}.";
        }
    }

    /// <summary>
    /// Changes the hand for the Gigapede scrapes, and installs them again when they are the ones in use.
    /// </summary>
    /// <param name="hand">Level 3 or 4.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeGigapedeHand(Int32 hand)
    {
        _settings.GigapedeLevel = hand;
        Save();
        return MakeAgain(Arenas.Gigapedes);
    }

    /// <summary>
    /// Changes how many Gigapedes come in together and how far apart the waves are, and installs them again when they are the ones in use.
    /// </summary>
    /// <param name="atOnce">How many come in together.</param>
    /// <param name="gap">The seconds from one wave to the next.</param>
    /// <returns>How it went.</returns>
    public Outcome ChangeGigapedes(Int32 atOnce, Int32 gap)
    {
        const Int32 CST_MOST = 10, CST_LONGEST_GAP = 300;
        _settings.GigapedesAtOnce = Math.Clamp(atOnce, 1, CST_MOST);
        _settings.GigapedeGap = Math.Clamp(gap, 1, CST_LONGEST_GAP);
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
        String page = Path.Combine(Places.Data, "coach.html");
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
