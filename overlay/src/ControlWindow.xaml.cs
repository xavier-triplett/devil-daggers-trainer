// The window you use outside the game. It shows what is really installed and playing, read again
// twice a second, so it stays right when the menu or the sensitivity test changes something.
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// Practice modes and the settings for the selected mode.
/// </summary>
public partial class ControlWindow : Window
{
    private const Int32 CST_REFRESH_MS = 500, CST_MESSAGE_MS = 6000, CST_SURE_MS = 4000, CST_STARTING_MS = 20000;

    private readonly Controls _controls;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CST_REFRESH_MS) };
    private String? _message;
    private Int64 _messageUntil, _sureUntil, _startingUntil;

    public Action? Quitting;

    [DllImport("dwmapi")]
    private static extern Int32 DwmSetWindowAttribute(nint window, Int32 attribute, in Int32 value, Int32 size);

    /// <summary>
    /// Builds the window without showing it.
    /// </summary>
    /// <param name="controls">What the buttons change.</param>
    public ControlWindow(Controls controls)
    {
        _controls = controls;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        if (!Features.CST_QUICK_AIM)
        {
            QuickAim.Visibility = Visibility.Collapsed;
        }
        if (!Features.CST_SKULL_ARENA)
        {
            SkullArena.Visibility = Visibility.Collapsed;
        }
        foreach (RadioButton mode in Modes.Children.OfType<RadioButton>())
        {
            mode.Click += (_, _) => Pick((String)mode.Tag);
        }
        foreach (RadioButton chip in Chips.Children.OfType<RadioButton>())
        {
            chip.Click += (_, _) => AskFor((String)chip.Tag);
        }
        Own.LostKeyboardFocus += (_, _) => AskFor(Own.Text);
        Own.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                AskFor(Own.Text);
            }
        };
        Connect(Seconds, OwnSecond, StartAtSecond);
        Connect(Homings, OwnHoming, StartWithHoming);
        Leviathan.Click += (_, _) => ShowUnlessFine(_controls.ChangeLateStart(_controls.StartAt, _controls.StartHoming, Leviathan.IsChecked == true));
        LastRun.Click += (_, _) => ShowUnlessFine(_controls.ChangeDeath(best: false));
        BestRun.Click += (_, _) => ShowUnlessFine(_controls.ChangeDeath(best: true));
        AgainstBest.Click += (_, _) => _controls.AgainstBest = AgainstBest.IsChecked == true;
        ShotgunHarder.Click += (_, _) => _controls.ShotgunHarder = ShotgunHarder.IsChecked == true;
        HomingHarder.Click += (_, _) => _controls.HomingHarder = HomingHarder.IsChecked == true;
        Blind.Click += (_, _) =>
        {
            _controls.Blind = Blind.IsChecked == true;
            Update();
        };
        Fill.Click += (_, _) => _controls.Fill = Fill.IsChecked == true;
        UseBest.Click += (_, _) => Tell(_controls.UseBestSpeed());
        StartOver.Click += (_, _) => Restart();
        Start.Click += (_, _) => StartGame();
        QuickAim.Click += (_, _) =>
        {
            Single? speed = _controls.Test.SavedBaseline();
            if (speed is not (> .001f and < 10))
            {
                Tell(new Outcome(false, "Could not read your sensitivity. Save your settings in Devil Daggers first."));
                return;
            }
            new AimWindow(speed.Value) { Owner = this }.ShowDialog();
        };
        Coach.Click += (_, _) => Tell(_controls.OpenCoach());
        Quit.Click += (_, _) => Quitting?.Invoke();
        _timer.Tick += (_, _) => Update();
        IsVisibleChanged += (_, _) => _timer.IsEnabled = IsVisible;
        Update();
    }

    /// <summary>
    /// Brings the window to the front.
    /// </summary>
    public void Open()
    {
        Update();
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        // Windows can refuse to hand over the focus. This still puts the window above the others.
        Topmost = true;
        Topmost = false;
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const Int32 CST_DARK_TITLE_BAR = 20;
        nint handle = new WindowInteropHelper(this).Handle;
        // Windows versions without a dark title bar refuse this, and the light one is fine there.
        DwmSetWindowAttribute(handle, CST_DARK_TITLE_BAR, value: 1, size: sizeof(Int32));
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        // The overlay is still needed after this window is out of the way.
        e.Cancel = true;
        Hide();
    }

    /// <summary>
    /// Switches to what was clicked.
    /// </summary>
    /// <param name="arena">The arena behind the button.</param>
    private void Pick(String arena)
    {
        Outcome outcome;
        if (arena == SpeedTest.CST_ARENA)
        {
            outcome = _controls.FindSpeed(over: false);
        }
        else
        {
            outcome = _controls.Pick(arena);
        }
        ShowUnlessFine(outcome);
    }

    /// <summary>
    /// Changes the homing numbers. An entry without a number in it is dropped.
    /// </summary>
    /// <param name="text">What was picked or typed.</param>
    private void AskFor(String text)
    {
        _controls.AskFor(text);
        ShowNumbers(force: true);
    }

    /// <summary>
    /// Makes a row of numbers and the box next to it do the same thing.
    /// </summary>
    /// <param name="chips">The numbers to click.</param>
    /// <param name="own">The box for your own.</param>
    /// <param name="use">What to do with the number.</param>
    private static void Connect(StackPanel chips, TextBox own, Action<String> use)
    {
        foreach (RadioButton chip in chips.Children.OfType<RadioButton>())
        {
            chip.Click += (_, _) => use((String)chip.Tag);
        }
        own.LostKeyboardFocus += (_, _) => use(own.Text);
        own.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                use(own.Text);
            }
        };
    }

    private void StartAtSecond(String text)
    {
        ChangeLateStart(text, _controls.StartAt, second => _controls.ChangeLateStart(second, _controls.StartHoming, _controls.LeviathanUp));
    }

    private void StartWithHoming(String text)
    {
        ChangeLateStart(text, _controls.StartHoming, homing => _controls.ChangeLateStart(_controls.StartAt, homing, _controls.LeviathanUp));
    }

    /// <summary>
    /// Uses a new number for the late start. Text that isn't a number changes nothing.
    /// </summary>
    /// <param name="text">What was picked or typed.</param>
    /// <param name="now">The number in use.</param>
    /// <param name="change">How to change it.</param>
    private void ChangeLateStart(String text, Int32 now, Func<Int32, Outcome> change)
    {
        Boolean number = Int32.TryParse(text, out Int32 wanted);
        if (number && wanted != now)
        {
            ShowUnlessFine(change(wanted));
        }
        ShowLateStart(force: true);
    }

    /// <summary>
    /// Throws the sensitivity rounds away, but only on the second click.
    /// </summary>
    private void Restart()
    {
        Int64 now = Environment.TickCount64;
        if (now > _sureUntil)
        {
            _sureUntil = now + CST_SURE_MS;
            StartOver.Content = "Click again to lose your rounds";
            return;
        }
        _sureUntil = 0;
        Outcome outcome = _controls.FindSpeed(over: true);
        ShowUnlessFine(outcome);
    }

    /// <summary>
    /// Starts the game. The button stays off for a while, because Steam can take some time to get going.
    /// </summary>
    private void StartGame()
    {
        Outcome outcome = _controls.StartGame();
        if (outcome.Worked)
        {
            _startingUntil = Environment.TickCount64 + CST_STARTING_MS;
        }
        ShowUnlessFine(outcome);
    }

    /// <summary>
    /// Shows what went wrong. When it went fine, the status line already says what to do next.
    /// </summary>
    /// <param name="outcome">How it went.</param>
    private void ShowUnlessFine(Outcome outcome)
    {
        if (!outcome.Worked)
        {
            Tell(outcome);
            return;
        }
        _message = null;
        Update();
    }

    /// <summary>
    /// Shows how something went in the status line for a few seconds.
    /// </summary>
    /// <param name="outcome">How it went.</param>
    private void Tell(Outcome outcome)
    {
        _message = outcome.Text;
        _messageUntil = Environment.TickCount64 + CST_MESSAGE_MS;
        Update();
    }

    /// <summary>
    /// Makes the window match what is installed and playing.
    /// </summary>
    public void Update()
    {
        String arena = _controls.Arena;
        foreach (RadioButton mode in Modes.Children.OfType<RadioButton>())
        {
            mode.IsChecked = (String)mode.Tag == arena;
        }
        ShotgunHarder.IsChecked = _controls.ShotgunHarder;
        HomingHarder.IsChecked = _controls.HomingHarder;
        Blind.IsChecked = _controls.Blind;
        // Without a bar there is nothing to shrink or hide.
        ShotgunHarder.IsEnabled = !_controls.Blind;
        HomingHarder.IsEnabled = !_controls.Blind;
        Fill.IsChecked = _controls.Fill;
        // The gauges share blind mode, but each has its own progression.
        ShotgunHarder.Visibility = arena is "shotgun" or "spiders" ? Visibility.Visible : Visibility.Collapsed;
        HomingHarder.Visibility = arena == "homing" ? Visibility.Visible : Visibility.Collapsed;
        Blind.Visibility = arena is "shotgun" or "spiders" or "homing" ? Visibility.Visible : Visibility.Collapsed;
        ShowAgainstBest(installed: arena == "normal");
        HomingPart.Visibility = arena == "homing" ? Visibility.Visible : Visibility.Collapsed;
        ShowNumbers(force: false);
        LatePart.Visibility = arena == Arenas.Late ? Visibility.Visible : Visibility.Collapsed;
        ShowLateStart(force: false);
        ShowDeath(installed: arena == Arenas.Death);
        ShowTest(installed: arena == SpeedTest.CST_ARENA);
        ShowStatus(arena);
    }

    /// <summary>
    /// Shows the switch for comparing with your best run, and which run that is.
    /// </summary>
    /// <param name="installed">Whether the normal game is installed, the only one it works in.</param>
    private void ShowAgainstBest(Boolean installed)
    {
        AgainstBest.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        AgainstBest.IsChecked = _controls.AgainstBest;
        Pace? best = _controls.BestPace;
        if (best == null)
        {
            AgainstBestNote.Text = "Play a normal run or watch your leaderboard replay to set a reference.";
            return;
        }
        AgainstBestNote.Text = $"Show gem and homing differences against your {best.Ticks / 60.0:0.00} s best, and the gems you have lost.";
    }

    /// <summary>
    /// Marks the homing numbers in use.
    /// </summary>
    /// <param name="force">Whether to replace what is being typed.</param>
    private void ShowNumbers(Boolean force)
    {
        Boolean known = false;
        foreach (RadioButton chip in Chips.Children.OfType<RadioButton>())
        {
            Boolean used = (String)chip.Tag == _controls.Numbers;
            chip.IsChecked = used;
            known = known || used;
        }
        if (force || !Own.IsKeyboardFocused)
        {
            Own.Text = known ? "" : _controls.Numbers;
        }
    }

    /// <summary>
    /// Shows where the late start begins and what it gives you.
    /// </summary>
    /// <param name="force">Whether to replace what is being typed.</param>
    private void ShowLateStart(Boolean force)
    {
        LateTile.Text = $"Start at {_controls.StartAt} seconds with {_controls.HomingGiven} homing.";
        Mark(Seconds, OwnSecond, _controls.StartAt, force);
        Mark(Homings, OwnHoming, _controls.StartHoming, force);
        RecordPace.Content = $"Record pace, {LateStart.RecordHoming(_controls.StartAt)}";
        Leviathan.IsChecked = _controls.LeviathanUp;
        // Before that it comes in by itself.
        Leviathan.Visibility = _controls.StartAt >= LateStart.CST_LEVIATHAN_AT ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Marks the number in use, or puts it in the box when it isn't one of the row.
    /// </summary>
    /// <param name="chips">The numbers to click.</param>
    /// <param name="own">The box for your own.</param>
    /// <param name="used">The number in use.</param>
    /// <param name="force">Whether to replace what is being typed.</param>
    private static void Mark(StackPanel chips, TextBox own, Int32 used, Boolean force)
    {
        Boolean known = false;
        foreach (RadioButton chip in chips.Children.OfType<RadioButton>())
        {
            Boolean match = (String)chip.Tag == $"{used}";
            chip.IsChecked = match;
            known = known || match;
        }
        if (force || !own.IsKeyboardFocused)
        {
            own.Text = known ? "" : $"{used}";
        }
    }

    /// <summary>
    /// Shows the deaths you can go back to.
    /// </summary>
    /// <param name="installed">Whether one of them is installed.</param>
    private void ShowDeath(Boolean installed)
    {
        DeathPoint? death = _controls.Death;
        DeathNote.Text = death == null ? "Play the normal game for a minute first." : $"Replay the last {LateStart.CST_LEAD_IN} seconds before death at {death.At:0} s.";
        DeathPart.Visibility = installed && death != null ? Visibility.Visible : Visibility.Collapsed;
        if (death == null)
        {
            return;
        }
        LastRun.Visibility = _controls.LastRunDeath == null ? Visibility.Collapsed : Visibility.Visible;
        LastRun.Content = $"Last run, {_controls.LastRunDeath?.At:0}";
        LastRun.IsChecked = !_controls.BestDeath;
        BestRun.Visibility = _controls.BestRunDeath == null ? Visibility.Collapsed : Visibility.Visible;
        BestRun.Content = $"Best run, {_controls.BestRunDeath?.At:0}";
        BestRun.IsChecked = _controls.BestDeath;
        String gems = death.Gear.Hand > 2 ? "homing" : "gems";
        DeathText.Text = $"Starts at {death.From} with a level {death.Gear.Hand} hand and {death.Gear.Gems} {gems}. The bigger enemies that were still up come back at full health. Skulls don't come back, and things can show up in other places.";
    }

    /// <summary>
    /// Shows how far the sensitivity test is and what it found.
    /// </summary>
    /// <param name="installed">Whether its arena is the one installed.</param>
    private void ShowTest(Boolean installed)
    {
        SpeedTest test = _controls.Test;
        Int32 done = test.Done;
        Boolean finished = test.Finished;
        if (finished)
        {
            TestNote.Text = $"Finished. Click to add {SpeedTest.CST_MORE} more rounds.";
        }
        else if (done > 0)
        {
            TestNote.Text = $"{done} of {test.Goal} rounds done. Click to carry on.";
        }
        else
        {
            TestNote.Text = "Compare look speeds in game over 9 rounds.";
        }

        TestPart.Visibility = installed || finished ? Visibility.Visible : Visibility.Collapsed;
        TestButtons.Visibility = done > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Environment.TickCount64 > _sureUntil)
        {
            StartOver.Content = "Start over";
        }
        Estimate? best = finished ? test.Best() : null;
        UseBest.Visibility = best != null && best.Clear ? Visibility.Visible : Visibility.Collapsed;
        if (best == null)
        {
            TestTitle.Text = $"{done} of {test.Goal} rounds done";
            TestText.Text = "Leave the six Squids alone and kill every skull. If a Squid dies, a new one comes in. Dying is fine, but restarting in the middle of a run loses its rounds.";
            return;
        }
        String range = $"{best.Low:0.000} to {best.High:0.000}";
        if (!best.Clear)
        {
            TestTitle.Text = "No speed clearly won";
            TestText.Text = $"The best could still be anywhere from {range}. More rounds may settle it.";
            return;
        }
        TestTitle.Text = $"Your best speed is about {best.Best:0.000}";
        TestText.Text = $"It's most likely somewhere from {range}. The coach has the full curve.";
        UseBest.Content = $"Set my look speed to {best.Best:0.000}";
    }

    /// <summary>
    /// Says what to do next to play what is installed.
    /// </summary>
    /// <param name="arena">The installed arena.</param>
    private void ShowStatus(String arena)
    {
        String? playing = _controls.ArenaInPlay();
        Boolean open = _controls.GameOpen;
        if (open)
        {
            _startingUntil = 0;
        }
        Boolean starting = Environment.TickCount64 < _startingUntil;
        // Hidden and not collapsed, so nothing below it jumps when the game opens.
        Start.Visibility = open ? Visibility.Hidden : Visibility.Visible;
        Start.IsEnabled = !starting;
        String text, color = "Hot";
        if (_message != null && Environment.TickCount64 < _messageUntil)
        {
            text = _message;
        }
        else if (starting)
        {
            text = "Devil Daggers is starting.";
        }
        else if (arena == "custom")
        {
            text = "An arena from another mod is installed. Picking one here keeps a copy of it.";
            color = "Muted";
        }
        else if (!open)
        {
            text = "Ready to start.";
        }
        else if (playing == null)
        {
            text = "Start a run to play this mode.";
        }
        else if (playing != arena || !_controls.UpToDate)
        {
            text = "Restart your run to switch modes.";
        }
        else
        {
            text = "Mode active.";
            color = "Good";
        }
        Status.Text = text;
        Dot.Fill = (Brush)FindResource(color);
    }
}
