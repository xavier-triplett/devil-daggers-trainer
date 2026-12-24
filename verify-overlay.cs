#:project overlay/src/DevilDaggersTrainer.csproj
#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property RootNamespace=VerifyOverlay
#:property EnableDefaultPageItems=false
#:property PublishAot=false
#:property ImplicitUsings=disable
#:property TieredCompilationQuickJitForLoops=false

// dotnet run --file verify-overlay.cs [-- overlay/runs]
// Exercises the real tracker and WPF renderer without launching the game or writing trainer data.
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DevilDaggersTrainer;
using Panel = DevilDaggersTrainer.Panel;
using View = DevilDaggersTrainer.View;

static class VerifyOverlay
{
    static View Release(int ticks)
    {
        Tracker tracker = new() { Shrinks = true, Level = 3 };
        float timer = Gun.Idle;
        double now = 0;
        void Step(int shoot)
        {
            timer = Gun.Step(timer, shoot);
            tracker.Tick(now += Gun.TickMs, 1, timer, shoot);
        }
        Step(Gun.Release);
        Step(0);
        Step(0);
        for (int i = 0; i < ticks; i++) Step(Gun.Hold);
        Step(Gun.Release);
        return tracker.Current;
    }

    static int GoldPixels(View view)
    {
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen()) new Panel { View = view }.Draw(dc, 1);
        RenderTargetBitmap bitmap = new((int)Panel.PanelWidth, (int)Panel.PanelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        int[] row = new int[bitmap.PixelWidth];
        bitmap.CopyPixels(new System.Windows.Int32Rect(0, (int)Panel.BarMiddle - 6, row.Length, 1), row, row.Length * 4, 0);
        return row.Count(p => (p & 0xffffff) == 0xffce3e);
    }

    static void CheckLauncher()
    {
        DirectoryInfo game = Directory.CreateTempSubdirectory("trainer-ui-");
        DirectoryInfo mods = game.CreateSubdirectory("mods");
        string slot = Path.Combine(mods.FullName, "survival");
        string standIn = Path.Combine(game.FullName, "dd.exe");
        try
        {
            Settings settings = new() { GameFolder = game.FullName, Blind = true };
            // Blind mode is off again the next time, also with a file from when it was still saved.
            if (System.Text.Json.JsonSerializer.Serialize(settings).Contains("\"Blind\"") || System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"Blind\":true}")!.Blind)
                throw new Exception("Blind mode was saved.");
            ControlWindow window = new(new Controls(settings, new Runs(), new Tracker(), new HomingTracker()));
            var title = (TextBlock)window.FindName("ModeTitle");
            var modes = ((StackPanel)window.FindName("Modes")).Children.OfType<RadioButton>();
            if (!new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch)
                .TryGetGlyphTypeface(out var face) || !face.FamilyNames.Values.Contains("Pit Serif"))
                throw new Exception("The launcher fell back to a system font.");
            foreach (string name in new[] { "normal" }.Concat(Arenas.All.Select(a => a.File)))
            {
                if (name != "normal") File.Copy(Path.Combine(AppContext.BaseDirectory, "arenas", name), slot, true);
                window.Update();
                var selected = modes.Single(m => m.IsChecked == true);
                if ((string)selected.Tag != name || title.Text != (string)selected.Content)
                    throw new Exception($"Wrong mode or heading for {name}.");
                var blind = (CheckBox)window.FindName("Blind");
                if ((blind.Visibility == Visibility.Visible) != (name is "shotgun" or "homing"))
                    throw new Exception($"Unexpected blind mode control for {name}.");
            }
            foreach (int hand in new[] { 3, 4 })
            {
                settings.GigapedeHand = hand;
                if (!Arenas.Use(settings, Arenas.Gigapedes)) throw new Exception("Couldn't install the Gigapedes.");
                window.Update();
                byte[] installed = File.ReadAllBytes(slot);
                string hash = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(installed));
                Gear expected = new(hand, hand == 3 ? 100 : 1000);
                if (LateStart.GearOf(installed) != expected || title.Text != "GIGAPEDE SCRAPES" || !Arenas.IsLatest(settings, hash)
                    || ((RadioButton)window.FindName($"Level{hand}")).IsChecked != true)
                    throw new Exception($"Wrong Gigapede scrapes for level {hand}.");
                settings.GigapedeHand = 7 - hand;
                if (Arenas.IsLatest(settings, hash)) throw new Exception("A changed Gigapede hand didn't ask for a restart.");
            }
            // Without a best run to go by, a late start gives the hand without farming.
            byte[]? own = Arenas.FromGame(new Settings());
            if (own != null)
            {
                Directory.CreateDirectory(Path.Combine(game.FullName, "dd"));
                File.WriteAllBytes(Path.Combine(game.FullName, "dd", "survival"), own);
                Controls controls = new(settings, new Runs(), new Tracker(), new HomingTracker());
                foreach (int second in new[] { 0, 5, 60, 100, 130, 159, 200, 259, 400, 1000 })
                {
                    settings.StartAt = second;
                    foreach (int homing in new[] { -1, 50 })
                    {
                        settings.StartHoming = homing;
                        if (controls.OnBestPace || controls.LateGear != (homing < 0 ? LateStart.GearWithFarming(own, second, farmed: 0) : LateStart.GearWithoutFarming(own, second, homing)))
                            throw new Exception($"Wrong late start at {second}, {controls.LateGear}.");
                    }
                }
                // Farmed gems add up with the ones without farming, across every hand.
                static int Total(Gear gear) => gear.Gems + gear.Hand switch { 1 => 0, 2 => 10, 3 => 70, _ => 220 };
                foreach (int second in new[] { 0, 60, 159, 225, 259, 400 })
                {
                    settings.StartAt = second;
                    foreach (int farmed in new[] { 0, 10, 70, 150, 220 })
                    {
                        controls.ChangeFarmed(farmed);
                        Gear gear = controls.LateGear!;
                        int total = Total(gear);
                        if (total != Total(controls.NoFarmGear!) + farmed || gear.Hand != (total < 10 ? 1 : total < 70 ? 2 : total < 220 ? 3 : 4))
                            throw new Exception($"Wrong late start at {second} with {farmed} farmed, {gear}.");
                    }
                }
                // Without the game's file here the trainer would go looking for the real one and install there.
                File.WriteAllBytes(standIn, []);
                if (!controls.Pick("normal").Worked || settings.GameFolder != game.FullName) throw new Exception("The checks would touch the real game.");
                // A late start begins with what spawns at that second and brings nothing back from before.
                foreach ((int second, int[] first, Gear gear) in new[] { (114, new[] { 2 }, new Gear(2, 25)), (174, [2, 3, 3, 3], new(3, 11)), (229, [0, 0, 0, 0, 0, 0], new(3, 57)), (259, [5, 5, 5], new(3, 81)), (261, [], new(4, 81)), (330, [1, 1, 1], new(4, 96)), (350, [4], new(4, 105)) })
                {
                    settings.StartAt = second;
                    controls.ChangeFarmed(0);
                    if (!controls.Pick(Arenas.Late).Worked) throw new Exception("Couldn't install the late start.");
                    byte[] late = File.ReadAllBytes(slot);
                    var coming = LateStart.Schedule(late).Where(e => e.At < 1).ToArray();
                    if (!coming.Select(e => e.Enemy).SequenceEqual(first) || coming.Any(e => e.At != 0) || LateStart.GearOf(late) != gear || LateStart.StartOf(late) != second)
                        throw new Exception($"Wrong start at {second}, {LateStart.GearOf(late)} with {string.Join(" ", coming.Select(e => e.ToString()))}.");
                }
                // The Leviathan only comes back when asked.
                foreach (bool leviathan in new[] { false, true })
                {
                    controls.ChangeLateStart(400, Controls.CST_FROM_GEMS, leviathan);
                    if (LateStart.Schedule(File.ReadAllBytes(slot)).Any(e => e.Enemy == 4 && e.At < 10) != leviathan) throw new Exception("Wrong Leviathan in a late start.");
                }
                // Saved starts come back as they were, and saving under the same name replaces one.
                settings.StartAt = 259;
                controls.ChangeFarmed(19);
                controls.SaveStart("");
                controls.SaveStart("Scrape");
                controls.ChangeFarmed(13);
                controls.SaveStart("scrape");
                controls.ChangeLateStart(114, 33, false);
                SavedStart[] saved = [.. controls.SavedStarts];
                if (saved.Length != 2 || saved[0].Name != "259, 19 farmed" || saved.Any(controls.IsSet)) throw new Exception("Wrong saved starts.");
                foreach (SavedStart start in saved)
                    if (!controls.UseStart(start).Worked || !controls.IsSet(start) || controls.StartFarmed != start.Farmed) throw new Exception($"Couldn't go back to {start}.");
                var buttons = (WrapPanel)window.FindName("Saved");
                window.Update();
                if (buttons.Children.Count != 2) throw new Exception("The saved starts aren't in the window.");
                controls.ForgetStart(saved[0]);
                window.Update();
                if (buttons.Children.Count != 1) throw new Exception("A removed start is still in the window.");
                File.Delete(slot);
                File.Delete(Path.Combine(game.FullName, "dd", "survival"));
                Directory.Delete(Path.Combine(game.FullName, "dd"));
            }
            foreach (string asset in new[] { "pit.ttf", "sprites.png", "skulls.png" })
                if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "art", asset)))
                    throw new Exception($"Missing coach asset {asset}.");
        }
        finally
        {
            File.Delete(slot);
            File.Delete(standIn);
            mods.Delete();
            game.Delete();
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        // Register the WPF application resource pack before either window resolves its font.
        _ = new Application();
        View clean = Release(22), outside = Release(24);
        if (clean.Result != Result.Shotgun || outside.Result != Result.Shotgun || clean.Detail == outside.Detail
            || Release(15).Result != Result.TooEarly || Release(29).Result != Result.TooLate)
            throw new Exception("Release feedback did not distinguish a narrow target miss from a failed shot.");
        if (GoldPixels(clean) == 0 || GoldPixels(clean with { Hidden = true }) != 0 || GoldPixels(new HomingTracker().Current) == 0)
            throw new Exception("Unexpected target visibility.");
        Console.WriteLine("Shotgun, homing and blind HUD checks passed.");
        // The game's counter changes from gems to homing with the level 3 hand, also in a late start without a gem picked up yet.
        if (new Haul(Time: 0, Gems: 35, Homing: 0, Lost: 0, Eaten: 0, HandGems: 35).Counter != 35
            || new Haul(Time: 0, Gems: 0, Homing: 100, Lost: 0, Eaten: 0, HandGems: 70).Counter != 100
            || new Haul(Time: 0, Gems: 230, Homing: 8, Lost: 0, Eaten: 0, HandGems: 71).Counter != 8)
            throw new Exception("The gap isn't placed by the number in the game's counter.");
        // Level 4 takes the 150 homing that got you there. Measured in a run that then fired all 13 it had picked up since.
        (int[] held, int? levelFour) = Timeline.HomingOver([49, 50, 63, 63], [0, 0, 0, 13], new Gear(Hand: 3, Gems: 100));
        if (!held.SequenceEqual([149, 0, 13, 0]) || levelFour != 1) throw new Exception("Level 4 didn't take the homing.");
        CheckLauncher();
        Console.WriteLine("Launcher modes, font and coach assets passed.");

        if (args.Length == 0) return;
        int phases = 0;
        foreach (string file in Directory.EnumerateFiles(args[0], "*.ddreplay"))
        {
            Replay replay = new(File.ReadAllBytes(file));
            if (replay.Player == null && Arenas.NameOf(replay.Arena) != "normal") continue;
            Pace pace = Pace.Of(replay);
            Timeline line = Timeline.Of(replay);
            for (int second = 0, hand = 1; second <= line.Seconds; second++)
            {
                Gear gear = pace.GearAt(second);
                if (gear.Hand < hand || gear.Hand == 4 && gear.Gems != line[Count.Homing, second])
                    throw new Exception($"Wrong gear at {second} in {Path.GetFileName(file)}, {gear}.");
                hand = gear.Hand;
            }
            if (pace.GearAt(9999) != pace.GearAt(line.Seconds)) throw new Exception("A best run doesn't hold on to what it had at the end.");
            Report run = Coach.Study(replay, "normal");
            Gear last = pace.GearAt(line.Seconds);
            // The end can be up to a second after the last whole one.
            if (run.Next is not { } next || next.ReachedAt == null && next.Hand <= last.Hand || next.ReachedAt != null && last.Hand < 3)
                throw new Exception($"Wrong next hand in {Path.GetFileName(file)}, {run.Next} after {last}.");
            // A new best is held up against the best from before it, not against its own copy from the leaderboard or a later run.
            Report best = run with { Id = "best", Record = false, Seconds = 300, Ended = new DateTime(2026, 1, 3) };
            Report copy = best with { Id = "copy", Record = true, Seconds = 300.5, Ended = new DateTime(2026, 1, 5) };
            Report beaten = best with { Id = "beaten", Seconds = 250, Ended = new DateTime(2026, 1, 1) };
            Report[] played = [best, copy, beaten, beaten with { Id = "short", Seconds = 90 }, beaten with { Id = "later", Seconds = 290, Ended = new DateTime(2026, 1, 4) }, beaten with { Id = "late", Seconds = 299, Arena = Arenas.Late }];
            foreach (Report top in new[] { best, copy })
                if (Runs.Beaten(top, played) is not { Previous.Id: "beaten", Ids: ["best", "copy"] }) throw new Exception("Wrong previous best.");
            if (Runs.Beaten(best, [best, copy]).Previous != null) throw new Exception("A first best run had a previous one.");
            System.Collections.Generic.List<double[]> points = [];
            Timeline timeline = Timeline.Of(replay, points);
            foreach (Part part in run.Parts)
            {
                int count = timeline.Between(Count.Moving, part.From, part.To);
                if (part.Moving != count || part.Aim.Count != Math.Min(260, count))
                    throw new Exception($"Incorrect sample size in {part.Name}.");
                if (count > 0 && part.Behind != Math.Round(100.0 * timeline.Between(Count.Behind, part.From, part.To) / count))
                    throw new Exception($"Incorrect share of trailing shots in {part.Name}.");
                for (int i = 0; i < part.Aim.Count; i++)
                {
                    int index = timeline[Count.Moving, part.From] + i * count / part.Aim.Count;
                    if (!points[index].SequenceEqual(part.Aim[i])) throw new Exception($"Wrong shot in {part.Name}.");
                }
                phases++;
            }
        }
        if (phases == 0) throw new Exception("No comparable normal runs found.");
        Console.WriteLine($"Checked {phases} replay phases.");
    }
}
