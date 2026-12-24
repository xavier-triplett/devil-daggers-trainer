// What happens while the trainer runs: the menu bar item, and ten times a second a look at whether
// the overlays belong on the screen.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// The running trainer.
/// </summary>
public partial class App : Application
{
    private const Int32 CST_LOOK_MS = 100, CST_NOTICE_MS = 5000, CST_SAVED_RUNS_MS = 1500, CST_PATIENCE_MS = 3000;

    private readonly Controls _controls = Program.Controls;
    private OverlayWindow _overlay = null!;
    private GapWindow _gap = null!;
    private ControlWindow _window = null!;
    private Double _noticeUntil, _waitingSince, _nextSavedRuns;

    /// <inheritdoc />
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        // The checks open the window without the rest of the trainer.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Start(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _overlay = new OverlayWindow { Source = () => Program.Game?.Shown ?? Program.Tracker.Current };
        _gap = new GapWindow();
        _window = new ControlWindow(_controls) { Quitting = () => desktop.Shutdown() };
        TrayIcon.SetIcons(this, [MenuBarItem(desktop)]);
        // Opening the app again while it runs brings the window back.
        if (this.TryGetFeature<IActivatableLifetime>() is { } lifetime)
        {
            lifetime.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen)
                {
                    _window.Open();
                }
            };
        }
        DispatcherTimer timer = new(TimeSpan.FromMilliseconds(CST_LOOK_MS), DispatcherPriority.Normal, (_, _) => Look());
        timer.Start();
        desktop.Exit += (_, _) =>
        {
            timer.Stop();
            _controls.Save();
            _overlay.Dispose();
            _gap.Dispose();
        };
        Program.StartReading();
        _window.Open();
    }

    /// <summary>
    /// Shows the overlays when the game is in front and there is something to show.
    /// </summary>
    private void Look()
    {
        Game? game = Program.Game;
        Boolean inFront = game != null && Mac.InFront() == game.Process.Id;
        Boolean playing = inFront && game!.InSandbox, inRun = game is { InRun: true };
        if (inRun)
        {
            Program.Card = null;
        }
        Boolean notice = Game.Now < _noticeUntil && !inRun;
        Boolean card = !notice && !inRun && inFront && Program.Card != null && Game.Now < Program.CardUntil;
        if (Game.Now > _nextSavedRuns)
        {
            _nextSavedRuns = Game.Now + CST_SAVED_RUNS_MS;
            if (game != null && !inRun)
            {
                Program.Runs.LookForSaved();
            }
            if (Program.Settings.Level != Program.Tracker.Level)
            {
                _controls.Save();
            }
        }
        Boolean waiting = playing && !game!.Ready;
        if (!waiting)
        {
            _waitingSince = 0;
        }
        else if (_waitingSince == 0)
        {
            _waitingSince = Game.Now;
        }
        if (!notice)
        {
            _overlay.Card = card ? Program.Card : null;
        }
        if (card)
        {
            _overlay.Notice = null;
        }
        if (playing)
        {
            _noticeUntil = 0;
            String slow = Game.Now - _waitingSince > CST_PATIENCE_MS ? "The overlay can't find the shot timer." : "One moment.";
            _overlay.Notice = waiting ? slow : null;
        }
        Gap? gap = inFront ? _controls.GapIn(game) : null;
        Area? inside = playing || card || gap != null ? Mac.WindowOf(game!.Process.Id) : null;
        ShowOverlay(inside, playing, card, notice);
        Haul? haul = game?.Haul;
        if (gap != null && haul != null && inside != null)
        {
            _gap.Show(gap, inside.Value, haul.Counter);
        }
        else
        {
            _gap.Hide();
        }
    }

    private void ShowOverlay(Area? inside, Boolean playing, Boolean card, Boolean notice)
    {
        const Double CST_BELOW_CROSSHAIR = .64, CST_NEAR_BOTTOM = .82;
        if ((playing || card) && inside != null)
        {
            _overlay.ShowOver(inside.Value, playing ? CST_BELOW_CROSSHAIR : CST_NEAR_BOTTOM);
        }
        else if (notice)
        {
            _overlay.ShowOver(Mac.Displays()[0].Area, CST_BELOW_CROSSHAIR);
        }
        else
        {
            _overlay.Hide();
        }
    }

    private void Say(String text)
    {
        _overlay.Card = null;
        _overlay.Notice = text;
        _noticeUntil = Game.Now + CST_NOTICE_MS;
    }

    /// <summary>
    /// Makes the skull in the menu bar and its menu.
    /// </summary>
    /// <param name="desktop">What to shut down when quitting.</param>
    /// <returns>The item.</returns>
    private TrayIcon MenuBarItem(IClassicDesktopStyleApplicationLifetime desktop)
    {
        List<Action> refresh = [];
        NativeMenuItem Item(String name, Action clicked)
        {
            NativeMenuItem item = new(name);
            item.Click += (_, _) => clicked();
            return item;
        }
        NativeMenuItem Checked(String name, Func<Boolean> on, Action clicked, NativeMenuItemToggleType kind = NativeMenuItemToggleType.CheckBox)
        {
            NativeMenuItem item = Item(name, clicked);
            item.ToggleType = kind;
            refresh.Add(() => item.IsChecked = on());
            return item;
        }

        NativeMenu arenas = [];
        foreach ((String file, String name) in Arenas.All.Concat([(Arenas.Late, "Late start"), (Arenas.Death, "Replay my death"), ("normal", "Normal game")]))
        {
            arenas.Add(Checked(name, () => _controls.Arena == file, () =>
            {
                Outcome picked = _controls.Pick(file);
                Say(picked.Worked ? $"{name}. Restart your run to play it." : picked.Text);
            }, NativeMenuItemToggleType.Radio));
        }
        NativeMenu numbers = [];
        foreach (String choice in new[] { HomingNumbers.CST_USUAL, "10", "12", "20", "10 12 20" })
        {
            String name = choice switch
            {
                HomingNumbers.CST_USUAL => "Random, " + choice,
                "10 12 20" => "10, 12 or 20",
                _ => "Always " + choice,
            };
            numbers.Add(Checked(name, () => _controls.Numbers == choice, () => _controls.AskFor(choice), NativeMenuItemToggleType.Radio));
        }
        NativeMenuItem start = Item("Start Devil Daggers", () => Say(_controls.StartGame().Text));
        NativeMenuItem shotgunHarder = Checked("Make shotgun harder as I improve", () => _controls.ShotgunHarder, () => _controls.ShotgunHarder = !_controls.ShotgunHarder);
        NativeMenuItem homingHarder = Checked("Make homing harder as I improve", () => _controls.HomingHarder, () => _controls.HomingHarder = !_controls.HomingHarder);
        refresh.Add(() =>
        {
            start.IsEnabled = !_controls.GameOpen;
            shotgunHarder.IsEnabled = homingHarder.IsEnabled = !_controls.Blind;
        });
        NativeMenu menu =
        [
            Item("Open the window", () => _window.Open()),
            start,
            Item("Open the coach", () => _controls.OpenCoach()),
            new NativeMenuItemSeparator(),
            new NativeMenuItem("Arena") { Menu = arenas },
            Checked("Compare with my best run", () => _controls.AgainstBest, () => _controls.AgainstBest = !_controls.AgainstBest),
            new NativeMenuItem("Homing numbers") { Menu = numbers },
            shotgunHarder,
            homingHarder,
            Checked("Blind mode", () => _controls.Blind, () => _controls.Blind = !_controls.Blind),
            new NativeMenuItemSeparator(),
            Item("Quit", () => desktop.Shutdown()),
        ];
        // macOS asks a menu for its items just before it opens.
        menu.NeedsUpdate += (_, _) => refresh.ForEach(update => update());
        refresh.ForEach(update => update());
        return new TrayIcon { Icon = Skull(), ToolTipText = "Devil Daggers Trainer", Menu = menu };
    }

    /// <summary>
    /// The skull from the trainer's own sprites, enlarged without blurring it.
    /// </summary>
    /// <returns>The icon.</returns>
    private static WindowIcon Skull()
    {
        const Int32 CST_SPRITE = 16, CST_SIZE = 64;
        using System.IO.Stream file = AssetLoader.Open(new Uri("avares://DevilDaggersTrainer/Assets/sprites.png"));
        using Bitmap sprites = new(file);
        using RenderTargetBitmap skull = new(new PixelSize(CST_SIZE, CST_SIZE));
        using (Avalonia.Media.DrawingContext canvas = skull.CreateDrawingContext())
        using (canvas.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            canvas.DrawImage(sprites, new Rect(0, 0, CST_SPRITE, CST_SPRITE), new Rect(0, 0, CST_SIZE, CST_SIZE));
        }
        System.IO.MemoryStream png = new();
        skull.Save(png);
        png.Position = 0;
        return new WindowIcon(png);
    }
}
