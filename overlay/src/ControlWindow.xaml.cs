// The window you use outside the game. It shows what is really installed and playing, read again
// twice a second, so it stays right when the menu changes something.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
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
    private const Int32 CST_REFRESH_MS = 500, CST_MESSAGE_MS = 6000, CST_STARTING_MS = 20000;

    private readonly Controls _controls;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CST_REFRESH_MS) };
    private IReadOnlyList<SavedStart> _savedShown = [];
    private String? _message;
    private Int64 _messageUntil, _startingUntil;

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
        Rect work = SystemParameters.WorkArea;
        MaxHeight = work.Height;
        if (Width > work.Width)
        {
            // Leave room for the window frame when scaling down the two columns.
            Double scale = (work.Width - 24) / Width;
            Layout.LayoutTransform = new ScaleTransform(scale, scale);
            Width = work.Width;
        }
        foreach (RadioButton mode in Modes.Children.OfType<RadioButton>())
        {
            mode.Click += (_, _) => ShowUnlessFine(_controls.Pick((String)mode.Tag));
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
        Connect(GigapedeCounts, OwnGigapedeCount, text => ChangeGigapedes(text, _controls.GigapedesAtOnce, count => _controls.ChangeGigapedes(count, _controls.GigapedeGap)));
        Connect(GigapedeGaps, OwnGigapedeGap, text => ChangeGigapedes(text, _controls.GigapedeGap, gap => _controls.ChangeGigapedes(_controls.GigapedesAtOnce, gap)));
        NoFarming.Click += (_, _) => Farm(0);
        const Int32 CST_FARM_STEP = 1;
        LessFarmed.Click += (_, _) => Farm(_controls.StartFarmed - CST_FARM_STEP);
        MoreFarmed.Click += (_, _) => Farm(_controls.StartFarmed + CST_FARM_STEP);
        Farmed.LostKeyboardFocus += (_, _) => FarmTyped();
        Farmed.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                FarmTyped();
            }
        };
        Leviathan.Click += (_, _) => ShowUnlessFine(_controls.ChangeLateStart(_controls.StartAt, _controls.StartHoming, Leviathan.IsChecked == true));
        SaveStart.Click += (_, _) => SaveTyped();
        StartName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SaveTyped();
            }
        };
        Level3.Click += (_, _) => ShowUnlessFine(_controls.ChangeGigapedeHand(3));
        Level4.Click += (_, _) => ShowUnlessFine(_controls.ChangeGigapedeHand(4));
        LastRun.Click += (_, _) => ShowUnlessFine(_controls.ChangeDeath(best: false));
        BestRun.Click += (_, _) => ShowUnlessFine(_controls.ChangeDeath(best: true));
        LateLost.Click += (_, _) => _controls.LateLost = LateLost.IsChecked == true;
        LateShotgun.Click += (_, _) =>
        {
            _controls.LateShotgun = LateShotgun.IsChecked == true;
            Update();
        };
        NormalCounts.Click += (_, _) => _controls.NormalCounts = NormalCounts.IsChecked == true;
        AgainstBest.Click += (_, _) => _controls.AgainstBest = AgainstBest.IsChecked == true;
        HomingHarder.Click += (_, _) => _controls.HomingHarder = HomingHarder.IsChecked == true;
        Blind.Click += (_, _) =>
        {
            _controls.Blind = Blind.IsChecked == true;
            Update();
        };
        Fill.Click += (_, _) => _controls.Fill = Fill.IsChecked == true;
        Start.Click += (_, _) => StartGame();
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
    private static void Connect(System.Windows.Controls.Panel chips, TextBox own, Action<String> use)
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

    /// <summary>
    /// Uses a new number for the Gigapede scrapes. Text that isn't a number changes nothing.
    /// </summary>
    /// <param name="text">What was picked or typed.</param>
    /// <param name="now">The number in use.</param>
    /// <param name="change">How to change it.</param>
    private void ChangeGigapedes(String text, Int32 now, Func<Int32, Outcome> change)
    {
        Boolean number = Int32.TryParse(text, out Int32 wanted);
        if (number && wanted != now)
        {
            ShowUnlessFine(change(wanted));
        }
        ShowGigapedes(force: true);
    }

    /// <summary>
    /// Shows how the Gigapede scrapes are set.
    /// </summary>
    /// <param name="force">Whether to replace what is being typed.</param>
    private void ShowGigapedes(Boolean force)
    {
        Level3.IsChecked = _controls.GigapedeHand == 3;
        Level4.IsChecked = _controls.GigapedeHand == 4;
        Mark(GigapedeCounts, OwnGigapedeCount, _controls.GigapedesAtOnce, force);
        Mark(GigapedeGaps, OwnGigapedeGap, _controls.GigapedeGap, force);
    }

    private void StartAtSecond(String text)
    {
        ChangeLateStart(text, _controls.StartAt, second => _controls.ChangeLateStart(second, _controls.StartHoming, _controls.LeviathanUp));
    }

    private void StartWithHoming(String text)
    {
        ChangeLateStart(text, _controls.StartHoming, homing => _controls.ChangeLateStart(_controls.StartAt, homing, _controls.LeviathanUp));
    }

    private void Farm(Int32 gems)
    {
        ShowUnlessFine(_controls.ChangeFarmed(gems));
        ShowLateStart(force: true);
    }

    private void SaveTyped()
    {
        _controls.SaveStart(StartName.Text);
        StartName.Text = "";
        ShowSaved();
    }

    /// <summary>
    /// Shows the saved starts and marks the one in use.
    /// </summary>
    private void ShowSaved()
    {
        // This runs twice a second. New buttons each time would lose the keyboard focus.
        if (!_savedShown.SequenceEqual(_controls.SavedStarts))
        {
            _savedShown = [.. _controls.SavedStarts];
            Saved.Children.Clear();
            foreach (SavedStart start in _savedShown)
            {
                RadioButton use = new() { Style = (Style)FindResource("Chip"), GroupName = "Saved", Content = start.Name, Tag = start, Margin = new Thickness(0) };
                use.Click += (_, _) =>
                {
                    ShowUnlessFine(_controls.UseStart(start));
                    ShowLateStart(force: true);
                };
                Button forget = new() { Style = (Style)FindResource("Plain"), Content = "\u00d7", ToolTip = "Remove" };
                AutomationProperties.SetName(forget, $"Remove {start.Name}");
                forget.Click += (_, _) =>
                {
                    _controls.ForgetStart(start);
                    ShowSaved();
                };
                StackPanel both = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 8) };
                both.Children.Add(use);
                both.Children.Add(forget);
                Saved.Children.Add(both);
            }
        }
        foreach (RadioButton use in Saved.Children.OfType<StackPanel>().SelectMany(both => both.Children.OfType<RadioButton>()))
        {
            use.IsChecked = _controls.IsSet((SavedStart)use.Tag);
        }
    }

    private void FarmTyped()
    {
        // A typed 0 still counts as a change when something else decides what you hold.
        Int32 now = _controls.StartHoming == Controls.CST_FROM_GEMS ? _controls.StartFarmed : -1;
        ChangeLateStart(Farmed.Text, now, _controls.ChangeFarmed);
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
        RadioButton? selected = null;
        foreach (RadioButton mode in Modes.Children.OfType<RadioButton>())
        {
            mode.IsChecked = (String)mode.Tag == arena;
            if (mode.IsChecked == true) selected = mode;
        }
        ModeTitle.Text = selected?.Content as String ?? "CUSTOM ARENA";
        ModeNote.Text = arena switch
        {
            Arenas.Late => _controls.LateGear is { } gear
                ? $"Start at {_controls.StartAt} seconds with {Holding(gear)}."
                : $"Start at {_controls.StartAt} seconds.",
            Arenas.Gigapedes => _controls.GigapedeText,
            Arenas.Death => _controls.Death is { } death
                ? $"Replay the last {LateStart.CST_LEAD_IN} seconds before death at {death.At:0} s."
                : "Play the normal game for a minute first.",
            _ => selected == null ? "An arena from another mod is installed." : AutomationProperties.GetHelpText(selected)
        };
        HomingHarder.IsChecked = _controls.HomingHarder;
        Blind.IsChecked = _controls.Blind;
        // Without a bar there is nothing to hide.
        HomingHarder.IsEnabled = !_controls.Blind;
        Fill.IsChecked = _controls.Fill;
        // The gauges share blind mode, but only homing gets harder.
        HomingHarder.Visibility = arena == "homing" ? Visibility.Visible : Visibility.Collapsed;
        Blind.Visibility = arena == "homing" || _controls.HasShotgunBar(arena) ? Visibility.Visible : Visibility.Collapsed;
        ShowAgainstBest(installed: arena == "normal");
        HomingPart.Visibility = arena == "homing" ? Visibility.Visible : Visibility.Collapsed;
        ShowNumbers(force: false);
        GigapedePart.Visibility = arena == Arenas.Gigapedes ? Visibility.Visible : Visibility.Collapsed;
        ShowGigapedes(force: false);
        LatePart.Visibility = arena == Arenas.Late ? Visibility.Visible : Visibility.Collapsed;
        ShowLateStart(force: false);
        ShowDeath(installed: arena == Arenas.Death);
        ShowStatus(arena);
    }

    /// <summary>
    /// Shows the switches for the counts and for comparing with your best run, and which run that is.
    /// </summary>
    /// <param name="installed">Whether the normal game is installed, the only one they work in.</param>
    private void ShowAgainstBest(Boolean installed)
    {
        NormalCounts.Visibility = AgainstBest.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        NormalCounts.IsChecked = _controls.NormalCounts;
        AgainstBest.IsChecked = _controls.AgainstBest;
        Pace? best = _controls.BestPace;
        if (best == null)
        {
            AgainstBestNote.Text = "Play a normal run or watch your leaderboard replay to set a reference.";
            return;
        }
        AgainstBestNote.Text = $"Show how many gems and homing you are ahead of or behind your {best.Ticks / 60.0:0.00} s best.";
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
        Mark(Seconds, OwnSecond, _controls.StartAt, force);
        Int32 used = _controls.StartHoming, farmed = _controls.StartFarmed;
        Gear? best = _controls.BestPace?.GearAt(_controls.StartAt);
        Gear? plain = _controls.NoFarmGear;
        // The first two hands have no homing to choose.
        Boolean homing = _controls.HasHomingChoice;
        LikeBest.Content = $"My best run, {best?.Gems}";
        LikeBest.Visibility = best == null ? Visibility.Collapsed : Visibility.Visible;
        LikeBest.IsChecked = _controls.OnBestPace;
        NoFarming.Content = plain == null ? "No farming" : $"No farming, {plain.Gems}";
        // Your own homing does nothing for a hand without any, so there it comes down to no farming.
        NoFarming.IsChecked = (used == Controls.CST_FROM_GEMS && farmed == 0) || (used >= 0 && !homing);
        HomingTitle.Text = homing ? "Homing to start with" : "Gems to start with";
        OwnHoming.Visibility = homing ? Visibility.Visible : Visibility.Collapsed;
        if (force || !OwnHoming.IsKeyboardFocused)
        {
            OwnHoming.Text = used >= 0 ? $"{used}" : "";
        }
        if (force || !Farmed.IsKeyboardFocused)
        {
            Farmed.Text = farmed > 0 ? $"{farmed}" : "";
        }
        LessFarmed.IsEnabled = farmed > 0;
        LateLost.IsChecked = _controls.LateLost;
        LateShotgun.IsChecked = _controls.LateShotgun;
        Leviathan.IsChecked = _controls.LeviathanUp;
        ShowSaved();
        // Until then it comes in by itself.
        Leviathan.Visibility = _controls.StartAt > LateStart.CST_LEVIATHAN_AT ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Marks the number in use, or puts it in the box when it isn't one of the row.
    /// </summary>
    /// <param name="chips">The numbers to click.</param>
    /// <param name="own">The box for your own.</param>
    /// <param name="used">The number in use.</param>
    /// <param name="force">Whether to replace what is being typed.</param>
    private static void Mark(System.Windows.Controls.Panel chips, TextBox own, Int32 used, Boolean force)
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

    private static String Holding(Gear gear)
    {
        return $"a level {gear.Hand} hand and {gear.Gems} {(gear.Hand > 2 ? "homing" : "gems")}";
    }

    /// <summary>
    /// Shows the deaths you can go back to.
    /// </summary>
    /// <param name="installed">Whether one of them is installed.</param>
    private void ShowDeath(Boolean installed)
    {
        DeathPoint? death = _controls.Death;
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
        DeathText.Text = $"Starts at {death.From} with {Holding(death.Gear)}. The bigger enemies that were still up come back at full health. Skulls don't come back, and things can show up in other places.";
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
