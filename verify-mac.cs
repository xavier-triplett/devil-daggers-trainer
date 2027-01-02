#:project mac/src/DevilDaggersTrainer.Mac.csproj
#:package Avalonia.Headless@11.3.24
#:property TargetFramework=net10.0
#:property RootNamespace=VerifyMac
#:property AllowUnsafeBlocks=true
#:property EnableDefaultAvaloniaItems=false
#:property EnableDefaultItems=false
#:property PublishAot=false
#:property ImplicitUsings=disable
#:property TieredCompilationQuickJitForLoops=false

// dotnet run --file verify-mac.cs [-- folder for pictures]
// Exercises the Mac version's memory reading, drawing and window without launching the game or writing trainer data.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using DevilDaggersTrainer;
using SkiaSharp;
using Controls = DevilDaggersTrainer.Controls;
using Panel = DevilDaggersTrainer.Panel;
using View = DevilDaggersTrainer.View;

static unsafe class VerifyMac
{
    // The Mac layout, but in this program's own memory, which macOS allows without a password.
    sealed class FakeGame : IDisposable
    {
        private const Int32 CST_VERSE = 0x900, CST_HERO = 0x420, CST_TYPE = 0x5ca1ab1e;
        private readonly Byte* _stats = (Byte*)NativeMemory.AllocZeroed(CST_VERSE);
        private readonly Byte* _hero = (Byte*)NativeMemory.AllocZeroed(CST_HERO);
        private readonly nint* _global = (nint*)NativeMemory.AllocZeroed((nuint)sizeof(nint));

        public Layout Layout => new((nint)_global, CST_TYPE, Clock: 0x328, Alive: 0x32c);

        public FakeGame()
        {
            "__ddstats__"u8.CopyTo(new Span<Byte>(_stats, 11));
            *_global = (nint)_stats;
            *(Int64*)_hero = CST_TYPE;
            Stat(0xf4, 3);
            _stats[Layout.Alive] = 1;
        }

        public nint Player => (nint)_hero;
        public void Stat(Int32 at, Int32 value) => *(Int32*)(_stats + at) = value;
        public void Switch(Int32 at, Boolean on) => _stats[0x7bc + at] = on ? (Byte)1 : (Byte)0;
        public void Arena(String hash) => Convert.FromHexString(hash).CopyTo(new Span<Byte>(_stats + 0xd0, 16));
        public void Hero(Int32 at, Int32 value) => *(Int32*)(_hero + at) = value;

        public void Tick(Int32 tick, Single timer, Int32 shoot)
        {
            *(Single*)(_hero + 0x34c) = timer;
            Hero(0x100, shoot);
            Hero(0x3f0, tick);   // something always changes in a live player
            *(Single*)(_stats + Layout.Clock) = tick / 60f;
        }

        public void Dispose()
        {
            NativeMemory.Free(_stats);
            NativeMemory.Free(_hero);
            NativeMemory.Free(_global);
        }
    }

    static void Check(Boolean right, String wrong)
    {
        if (!right) throw new Exception(wrong);
    }

    static void CheckReading()
    {
        Check(Layout.For(0x10000000) == new Layout(0x10202e78, 0x101f7760, 0x328, 0x32c), "Wrong places in the game.");
        using FakeGame fake = new();
        Tracker tracker = new();
        List<Result> results = [];
        tracker.Judged += (result, _, _, _) => results.Add(result);
        Boolean lateShotgun = false;
        using Game game = new(Process.GetCurrentProcess(), tracker, fake.Layout) { LateShotgun = () => lateShotgun };
        // Only shotgun practice gets the shotgun bar. An unknown arena and the Gigapedes get none.
        foreach (String other in new[] { "00112233445566778899aabbccddeeff", "1b9450ab074afa10ee0d9797f079d4a6" })
        {
            fake.Arena(other);
            game.Poll();
            Check(game.InRun && !game.InSandbox, "Another arena got the shotgun bar.");
        }
        // A late start has the bar while it is switched on, also in the middle of a run.
        const String CST_LATE = "0123456789abcdef0123456789abcdef";
        Arenas.Remember(new Settings { Made = [new MadeArena(CST_LATE, Arenas.Late, Goal: 0)] });
        fake.Arena(CST_LATE);
        foreach (Boolean on in new[] { false, true, false })
        {
            lateShotgun = on;
            game.Poll();
            Check(game.InRun && game.InSandbox == on && tracker.InFight, "Wrong shotgun bar in a late start.");
        }
        fake.Arena("cbd2a12e1ed2c28bdaf7826c9f78591a");
        Int32 tick = 0;
        Single timer = Gun.Idle;
        void Step(Int32 shoot)
        {
            timer = Gun.Step(timer, shoot);
            fake.Tick(++tick, timer, shoot);
            // Twice to see the time hold still, and once more to take it in.
            for (Int32 i = 0; i < 3; i++) game.Poll();
        }
        fake.Tick(tick, timer, 0);
        // Only a player that keeps changing is taken for the real one.
        using (Timer alive = new(_ => fake.Hero(0x3f0, Environment.TickCount), null, 0, 5))
        {
            for (Int32 i = 0; i < 40 && !game.Ready; i++)
            {
                game.Poll();
                Thread.Sleep(50);
            }
        }
        const BindingFlags CST_PRIVATE = BindingFlags.NonPublic | BindingFlags.Instance;
        List<nint> found = (List<nint>)typeof(Game).GetMethod("Objects", CST_PRIVATE)!.Invoke(game, [fake.Layout.PlayerType])!;
        Check(found.Contains(fake.Player), "The search missed the player.");
        // The reader's own buffers hold copies of the player, and only here are they in the same memory. It may have settled on one.
        typeof(Game).GetField("_playerAt", CST_PRIVATE)!.SetValue(game, fake.Player);
        Check(game.Ready && game.InSandbox && game.InRun && !tracker.InFight, "The player wasn't found.");
        Step(Gun.Release);
        Step(0);
        Step(0);
        for (Int32 i = 0; i < 22; i++) Step(Gun.Hold);
        Step(Gun.Release);
        Step(0);
        Check(results.SequenceEqual([Result.Shotgun, Result.Shotgun]) && tracker.Misreads == 0, $"Wrong shots, {String.Join(" ", results)}.");

        fake.Arena("569fead87abf4d30fdee4231a6398051");
        foreach ((Int32 at, Int32 value) in new[] { (0x38, 230), (0x4c, 71), (0x50, 8), (0x54, 5), (0x58, 2) }) fake.Stat(at, value);
        foreach ((Boolean display, Boolean gems) in new[] { (true, true), (true, false), (false, true) })
        {
            fake.Switch(0, display);
            fake.Switch(4, gems);
            Thread.Sleep(150);
            game.Poll();
            Check(game.GemCounterShown == (display && gems), "Wrong state for the gem counter.");
        }
        Check(game.Arena == "normal" && game.Haul is { Gems: 230, Homing: 8, Lost: 5, Eaten: 2, Counter: 8 }, $"Wrong haul, {game.Haul}.");
        fake.Stat(0xf4, 0);
        game.Poll();
        Check(!game.InRun && game.Haul == null, "The run didn't end.");
    }

    static void CheckRefusal()
    {
        // The first process belongs to the system, so this is refused without a password window.
        Boolean refused = false;
        try
        {
            using Game game = new(Process.GetProcessById(1), new Tracker());
        }
        catch (NoAccessException)
        {
            refused = true;
        }
        Check(refused, "A refusal wasn't told apart from other trouble.");
    }

    static void CheckDrawing(String? pictures)
    {
        using Picture picture = new(Panel.PanelWidth, Panel.PanelHeight, scale: 2);
        Int32 Gold(Panel panel, String name)
        {
            picture.Draw(panel.Draw);
            Save(picture.Bitmap, pictures, name);
            Int32 row = (Int32)(Panel.BarMiddle - 6) * 2;
            return Enumerable.Range(0, picture.Bitmap.Width).Count(x => picture.Bitmap.GetPixel(x, row) == new SKColor(0xff, 0xce, 0x3e));
        }
        View shotgun = new Tracker().Current;
        Check(Gold(new Panel { View = shotgun with { FillAt = .4 } }, "shotgun") > 0 && Gold(new Panel { View = shotgun with { Hidden = true } }, "blind") == 0
            && Gold(new Panel { View = new HomingTracker().Current }, "homing") > 0, "Unexpected target visibility.");
        Gold(new Panel { Card = new Card("Let go sooner", "You held on too long after most shotguns. A quick click right after each one starts the next in time, and leaves you more room to look around for skulls.") }, "card");
        using Picture gap = new(230, 46, scale: 4.5);
        gap.Draw(canvas =>
        {
            canvas.Clear(SKColors.DimGray);
            GapWindow.Draw(canvas, new Gap(Gems: 12, Homing: -7, HasHoming: true, Lost: 3, Eaten: 1, Farmed: 18));
        });
        Save(gap.Bitmap, pictures, "gap");
        Check(Hud.Pixel.FamilyName == "Pit Serif", "The overlay fell back to a system font.");
    }

    static void Save(SKBitmap picture, String? folder, String name)
    {
        if (folder == null) return;
        using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
        picture.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    static void CheckWindow(String home, Byte[]? own, String? pictures)
    {
        String folder = Path.Combine(home, "Library", "Application Support", "Steam", Places.CST_GAME_IN_LIBRARY);
        Check(!new Settings().FindGame(), "The checks would touch the real game.");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Combine(folder, "..", "MacOS"));
        File.WriteAllText(Path.Combine(folder, Places.CST_GAME_PROGRAM), "");
        if (own != null)
        {
            Directory.CreateDirectory(Path.Combine(folder, "dd"));
            File.WriteAllBytes(Path.Combine(folder, "dd", "survival"), own);
        }
        Settings settings = new();
        Check(settings.FindGame() && settings.GameFolder == folder, "The game wasn't found.");
        Places.Prepare();
        Check(File.Exists(Path.Combine(Places.Data, "coach.html")) && File.Exists(Path.Combine(Places.Data, "art", "pit.ttf")), "The coach page is missing.");

        String slot = Path.Combine(folder, "mods", "survival");
        Controls controls = new(settings, new Runs(), new Tracker(), new HomingTracker());
        ControlWindow window = new(controls);
        window.Open();
        T Find<T>(String name) where T : Control => window.FindControl<T>(name)!;
        String[] modes = own == null ? ["normal", "shotgun", "homing", "gigapedes"] : ["normal", "shotgun", "homing", "gigapedes", "late"];
        foreach (String mode in modes.Append("normal"))
        {
            RadioButton button = Find<StackPanel>("Modes").Children.OfType<RadioButton>().Single(m => (String)m.Tag! == mode);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(controls.Arena == mode && File.Exists(slot) == (mode != "normal"), $"Clicking {mode} installed {controls.Arena}.");
            Check(button.IsChecked == true && Find<CheckBox>("Blind").IsVisible == (mode is "shotgun" or "homing"), $"Wrong window for {mode}.");
            Check(Find<TextBlock>("ModeTitle").Text == Avalonia.Automation.AutomationProperties.GetName(button)!.ToUpperInvariant(), $"Wrong heading for {mode}.");
            if (pictures != null) window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"window-{mode}.png"));
        }
        if (own == null) return;
        controls.Pick(Arenas.Late);
        controls.ChangeLateStart(350, 50, false);
        controls.SaveStart("Levi");
        window.Update();
        Check(LateStart.StartOf(File.ReadAllBytes(slot)) == 350 && Find<WrapPanel>("Saved").Children.Count == 1, "Wrong late start.");
        // Somebody else's arena is kept.
        File.WriteAllText(slot, "another mod");
        controls.Pick("normal");
        Check(!File.Exists(slot) && Directory.GetFiles(Path.GetDirectoryName(slot)!, "survival-before-*").Length == 1, "Another mod's arena was lost.");
    }

    [STAThread]
    static void Main(String[] args)
    {
        String? pictures = args.Length == 0 ? null : Directory.CreateDirectory(args[0]).FullName;
        // The trainer works out its folders once, so it has to see the stand-in for the home folder from the start.
        String support = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");
        String arena = Path.Combine(support, "Steam", "steamapps", "common", "devildaggers", "Devil Daggers.app", "Contents", "Resources", "dd", "survival");
        String saved = Path.Combine(support, "Devil Daggers", "temp");
        Byte[]? own = File.Exists(arena) ? File.ReadAllBytes(arena) : null;
        String[] saves = Directory.Exists(saved) ? Directory.GetFiles(saved, "*.ddreplay") : [];
        DirectoryInfo home = Directory.CreateTempSubdirectory("trainer-mac-");
        Environment.SetEnvironmentVariable("HOME", home.FullName);
        Check(Places.Data.StartsWith(home.FullName) && Places.CST_USUAL_GAME_FOLDER.StartsWith(home.FullName), "The checks would touch real files.");
        try
        {
            foreach (String save in saves)
            {
                Replay run = new(File.ReadAllBytes(save));
                Check(run.Whole && run.Ticks.Count > 0, "Couldn't read a replay the game saved.");
                Coach.Study(run, Arenas.NameOf(run.Arena), null, 0);
            }
            Console.WriteLine($"Read {saves.Length} replays the game saved on this Mac.");
            CheckReading();
            CheckRefusal();
            Console.WriteLine("Memory reading, shot timing and gem counter checks passed.");
            Check(Mac.Displays() is { Count: > 0 } displays && displays[0].Area.Width > 0, "No screen found.");
            Check(Mac.InFront() > 0, "No program in front.");
            CheckDrawing(pictures);
            Console.WriteLine("Overlay drawing checks passed.");
            AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            CheckWindow(home.FullName, own, pictures);
            Console.WriteLine($"Window and arena checks passed{(own == null ? " without late starts, which need the game installed" : "")}.");
        }
        finally
        {
            home.Delete(recursive: true);
        }
    }
}
