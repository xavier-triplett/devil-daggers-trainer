using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DevilDaggersTrainer;

public static class Program
{
    private static readonly Tracker Tracker = new();
    private static readonly HomingTracker Homing = new();
    private static readonly Lock LogLock = new();
    private static StreamWriter? _log;
    private static readonly Runs Runs = new();
    private static readonly Settings Settings = Settings.Load();
    private static readonly SpeedTest Test = new(log: Write);
    private static readonly Controls Controls = new(Settings, Test, Runs, Tracker, Homing) { Game = () => _game, Log = Write };
    private static volatile Game? _game;
    private static volatile Card? _card;
    private static double _cardUntil;

    [STAThread]
    public static void Main()
    {
        // Both still have the first name of this app, so it never runs next to an older copy.
        using Mutex single = new(true, "ShotgunOverlay", out bool first);
        using EventWaitHandle openAgain = new(false, EventResetMode.AutoReset, "ShotgunOverlayOpen");
        if (!first)
        {
            // It is already running, so bring up that one's window. Without the permission it would only blink in the taskbar.
            Win32.AllowSetForegroundWindow(-1);
            openAgain.Set();
            return;
        }
        Win32.StayPunctual();
        try { _log = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "last-session.log")) { AutoFlush = true }; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        Write("overlay started");
        Arenas.Remember(Settings);
        if (!Settings.FindGame()) Write("could not find the game's folder yet");
        Tracker.Log = Write;
        LookSpeed.Log = Write;
        Tracker.Shrinks = Settings.ShrinkingGreen;
        Tracker.Level = Settings.Level;
        Tracker.Blind = Homing.Blind = Settings.Blind;
        Tracker.Refresh();
        Homing.Log = Write;
        Homing.Hides = Settings.HidingBar;
        Homing.Refresh();
        if (HomingNumbers.Parse(Settings.HomingNumbers) is { } saved) Homing.Use(saved);
        Runs.Log = Write;
        Runs.Test = Test;
        void Show(Card card) { Volatile.Write(ref _cardUntil, Game.Now + 15000); _card = card; }
        Runs.Studied = report => Show(new Card(report.Fix.Title, report.Fix.Text));
        Runs.Tested = card =>
        {
            Show(card);
            if (Test.Finished) Arenas.Use(Settings, Test.ArenaBefore);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _game?.GiveBack();
        Thread reader = new(Watch) { IsBackground = true, Priority = ThreadPriority.Highest };

        Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using OverlayWindow window = new() { Source = () => _game?.Shown ?? Tracker.Current };
        Win32.Borderless borderless = new();
        using GapWindow gapWindow = new();
        Forms.ToolStripMenuItem fill = new("Fill the screen"), shotgunHarder = new("Make shotgun harder as I improve"), homingHarder = new("Make homing harder as I improve"), blind = new("Blind mode");
        Forms.ToolStripMenuItem againstBest = new("Compare with my best run");
        againstBest.Click += (_, _) => Controls.AgainstBest = !Controls.AgainstBest;
        fill.Click += (_, _) => Controls.Fill = !Controls.Fill;
        shotgunHarder.Click += (_, _) => Controls.ShotgunHarder = !Controls.ShotgunHarder;
        homingHarder.Click += (_, _) => Controls.HomingHarder = !Controls.HomingHarder;
        blind.Click += (_, _) => Controls.Blind = !Controls.Blind;
        Forms.ToolStripMenuItem arena = new("Arena");
        // The sensitivity arena is only useful with its test, and that has its own item.
        foreach ((string file, string name) in Arenas.All.Where(a => a.File != SpeedTest.CST_ARENA).Concat([(Arenas.Late, "Late start"), (Arenas.Death, "Replay my death"), ("normal", "Normal game")]))
        {
            Forms.ToolStripMenuItem item = new(name) { Tag = file };
            item.Click += (_, _) =>
            {
                Outcome picked = Controls.Pick(file);
                Say(picked.Worked ? $"{name}. Restart your run to play it." : picked.Text);
            };
            arena.DropDownItems.Add(item);
        }
        arena.DropDownOpening += (_, _) =>
        {
            string current = Controls.Arena;
            foreach (Forms.ToolStripMenuItem item in arena.DropDownItems) item.Checked = (string)item.Tag! == current;
        };
        Forms.ToolStripMenuItem numbers = new("Homing numbers");
        Forms.ToolStripTextBox typed = new() { Text = Controls.Numbers, ToolTipText = "Type one number, a range like 5 to 30, or a list like 10 12 20" };
        void Ask(string text)
        {
            Controls.AskFor(text);
            typed.Text = Controls.Numbers;
        }
        foreach (string choice in new[] { HomingNumbers.CST_USUAL, "10", "12", "20", "10 12 20" })
            numbers.DropDownItems.Add(new Forms.ToolStripMenuItem(choice.Contains("to") ? "Random, " + choice : choice.Contains(' ') ? "10, 12 or 20" : "Always " + choice, null, (_, _) => Ask(choice)) { Tag = choice });
        numbers.DropDownItems.Add(new Forms.ToolStripSeparator());
        numbers.DropDownItems.Add(new Forms.ToolStripLabel("Or type your own, like 5 to 30"));
        numbers.DropDownItems.Add(typed);
        typed.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Forms.Keys.Enter) return;
            e.SuppressKeyPress = true;
            Ask(typed.Text);
            numbers.Owner?.Hide();
        };
        typed.LostFocus += (_, _) => Ask(typed.Text);
        numbers.DropDownOpening += (_, _) =>
        {
            typed.Text = Controls.Numbers;
            foreach (Forms.ToolStripMenuItem item in numbers.DropDownItems.OfType<Forms.ToolStripMenuItem>()) item.Checked = (string)item.Tag! == Controls.Numbers;
        };
        Forms.ToolStripMenuItem find = new("Find my sensitivity"), restart = new("Start the sensitivity test over"), use = new("Use my best sensitivity");
        find.Click += (_, _) => Say(Controls.FindSpeed(over: false).Text);
        restart.Click += (_, _) => Say(Controls.FindSpeed(over: true).Text);
        use.Click += (_, _) => Say(Controls.UseBestSpeed().Text);
        Forms.ContextMenuStrip menu = new();
        menu.Opening += (_, _) =>
        {
            shotgunHarder.Checked = Controls.ShotgunHarder;
            homingHarder.Checked = Controls.HomingHarder;
            blind.Checked = Controls.Blind;
            shotgunHarder.Enabled = homingHarder.Enabled = !Controls.Blind;
            fill.Checked = Controls.Fill;
            againstBest.Checked = Controls.AgainstBest;
            bool finished = Test.Finished;
            find.Text = finished ? $"Do {SpeedTest.CST_MORE} more sensitivity rounds" : Test.Done > 0 ? $"Find my sensitivity, {Test.Done} of {Test.Goal} rounds done" : "Find my sensitivity";
            restart.Visible = Test.Done > 0;
            use.Visible = finished && Test.Best() is { Clear: true };
            if (use.Visible) use.Text = $"Set my look speed to {Test.Best()!.Best:0.000}";
        };
        Forms.ToolStripMenuItem start = new("Start Devil Daggers");
        start.Click += (_, _) => Say(Controls.StartGame().Text);
        menu.Opening += (_, _) => start.Enabled = !Controls.GameOpen;
        ControlWindow controls = new(Controls) { Icon = WindowIcon(), Quitting = app.Shutdown };
        menu.Items.Add("Open the window", null, (_, _) => controls.Open());
        menu.Items.Add(start);
        menu.Items.Add("Open the coach", null, (_, _) => Controls.OpenCoach());
        if (Features.CST_SKULL_ARENA)
        {
            menu.Items.Add(find);
            menu.Items.Add(use);
            menu.Items.Add(restart);
        }
        menu.Items.Add(arena);
        menu.Items.Add(againstBest);
        menu.Items.Add(numbers);
        menu.Items.Add(shotgunHarder);
        menu.Items.Add(homingHarder);
        menu.Items.Add(blind);
        menu.Items.Add(fill);
        menu.Items.Add("Quit", null, (_, _) => app.Shutdown());
        using Forms.NotifyIcon tray = new() { Icon = MakeIcon(Forms.SystemInformation.SmallIconSize.Width), Text = "Devil Daggers Trainer", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) controls.Open(); };
        RegisteredWaitHandle again = ThreadPool.RegisterWaitForSingleObject(openAgain, (_, _) => app.Dispatcher.BeginInvoke(controls.Open), null, Timeout.Infinite, executeOnlyOnce: false);

        double noticeUntil = 0, waitingSince = 0, nextLook = 0;
        void Say(string text) { window.Card = null; window.Notice = text; noticeUntil = Game.Now + 5000; }
        controls.Open();

        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            Game? game = _game;
            nint gameWindow = 0;
            if (game != null) { try { gameWindow = game.Process.MainWindowHandle; if (gameWindow == 0) game.Process.Refresh(); } catch (InvalidOperationException) { } }
            if (!Controls.Fill) borderless.Undo();
            else if (gameWindow != 0) borderless.Apply(gameWindow);

            bool playing = game is { InSandbox: true } && Win32.IsForeground(game.Process.Id);
            bool inRun = game is { InRun: true }, inFront = game != null && Win32.IsForeground(game.Process.Id);
            if (inRun) _card = null;
            bool notice = Game.Now < noticeUntil && !inRun;
            string? hint = inFront ? game!.Hint : null;
            bool card = !notice && !inRun && inFront && _card != null && Game.Now < Volatile.Read(ref _cardUntil);
            if (Game.Now > nextLook)
            {
                nextLook = Game.Now + 1500;
                if (game != null && !inRun) Runs.LookForSaved();
                if (Settings.Level != Tracker.Level) Controls.Save();
            }
            waitingSince = playing && !game!.Ready ? waitingSince == 0 ? Game.Now : waitingSince : 0;
            if (!notice) window.Card = card ? _card : null;
            if (card) window.Notice = null;
            if (hint != null) (window.Card, window.Notice, noticeUntil) = (null, hint, 0);
            if (playing)
            {
                noticeUntil = 0;
                window.Notice = game!.Ready ? null : Game.Now - waitingSince > 3000 ? "The overlay can't find the shot timer." : "One moment.";
            }
            Win32.Rect area = default;
            bool over = playing || card || hint != null;
            if (over && !Win32.GetWindowRect(Win32.GetForegroundWindow(), out area)) over = false;
            if (over || notice)
            {
                if (!window.IsVisible) window.Show();
                window.PlaceOver(over ? area : PrimaryScreen(), playing || !over ? .64 : .82);
            }
            else if (window.IsVisible) window.Hide();
            ShowGap(gapWindow, game, gameWindow, inFront);
        };
        timer.Start();
        reader.Start();
        Runs.Start();
        app.Run();
        again.Unregister(null);
        _game?.GiveBack();
        Controls.Save();
        borderless.Undo();
        tray.Visible = false;
    }

    // Waits for the game and follows it. Goes back to waiting when the game closes,
    // so the overlay can be left open between launches.
    private static void Watch()
    {
        Win32.Sleeper sleeper = new();
        while (true)
        {
            Process[] all = Process.GetProcessesByName("dd");
            if (all.Length == 0) { Test.Mend(); Thread.Sleep(2000); continue; }
            try
            {
                using Game game = new(all[0], Tracker) { Log = Write, Finished = Runs.Add, Test = Test, Homing = Homing };
                Write("found the game");
                if (Path.GetDirectoryName(game.Process.MainModule?.FileName) is { } folder) Settings.GameFolder = folder;
                _game = game;
                while (!game.Process.HasExited)
                {
                    // Checking for the end is slow, so only do it now and then.
                    for (int i = 0; i < 500; i++)
                    {
                        double wait = game.Poll();
                        sleeper.Wait(wait);
                        if (wait >= 20) i += (int)wait;
                    }
                }
                Write($"game closed, waiting for it to open again. {Tracker.Misreads} result(s) so far the timing model did not expect");
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Write("could not read the game, trying again. " + e.Message);
                Thread.Sleep(1000);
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
    /// Shows how far the run in play is ahead of your best, next to the game's gem counter, while the game shows that counter.
    /// </summary>
    /// <param name="gapWindow">Where it is drawn.</param>
    /// <param name="game">The game, or null while it is closed.</param>
    /// <param name="gameWindow">The game's window.</param>
    /// <param name="inFront">Whether the game is the window in front.</param>
    private static void ShowGap(GapWindow gapWindow, Game? game, nint gameWindow, Boolean inFront)
    {
        Haul? haul = game?.Haul;
        Pace? best = Runs.BestPace;
        Boolean wanted = Controls.AgainstBest && inFront && game != null && game.GemCounterShown;
        if (!wanted || haul == null || best == null || gameWindow == 0)
        {
            gapWindow.Hide();
            return;
        }
        Gap? gap = best.Against(haul);
        if (gap == null)
        {
            gapWindow.Hide();
            return;
        }
        Boolean measured = Win32.ClientArea(gameWindow, out Win32.Rect client);
        if (!measured)
        {
            gapWindow.Hide();
            return;
        }
        gapWindow.Show(gap, client, haul.Gems);
    }

    private static void Write(string line)
    {
        lock (LogLock) _log?.WriteLine($"{DateTime.Now:HH.mm.ss.fff}  {line}");
    }

    private static Win32.Rect PrimaryScreen()
    {
        Drawing.Rectangle b = Forms.Screen.PrimaryScreen!.Bounds;
        return new Win32.Rect { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
    }

    private static ImageSource WindowIcon()
    {
        using Drawing.Icon icon = MakeIcon(48);
        return Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
    }

    private static Drawing.Icon MakeIcon(int size)
    {
        using Stream file = typeof(Program).Assembly.GetManifestResourceStream("dagger")!;
        return new Drawing.Icon(file, size, size);
    }
}
