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
        Tracker tracker = new();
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

    static void CheckSegments()
    {
        Enemy gigapede = new() { Kind = Kind.Gigapede };
        void Hit(int tick, int part, int times = 5)
        {
            for (int i = 0; i < times; i++) gigapede.Hits.Add((tick, new Dagger { Part = part }));
        }
        void Expect(int? now, params int[] missed)
        {
            Segments got = Segments.Of(gigapede, now);
            if (!got.Missed.SequenceEqual(missed)) throw new Exception($"Missed {string.Join(' ', got.Missed)} instead of {string.Join(' ', missed)} at {now}.");
        }
        foreach (int part in new[] { 2, 3, 5, 8, 20 }) Hit(100, part);
        Hit(110, 4, times: 4);
        // Not before the scrape has moved on, and never the start, the end or a long stretch.
        Expect(105);
        Expect(139, 6, 7);
        Expect(140, 4, 6, 7);
        Expect(null, 4, 6, 7);
        if (Segments.Of(gigapede).Left is not { Length: 50 } left || left[2] != 0 || left[4] != 1 || left[0] != 5) throw new Exception("Wrong hits left.");
        gigapede.Hits.Add((200, new Dagger { Part = 4, Type = 4 }));
        Expect(null, 6, 7);
    }

    // Reads a replay in pieces like the live coach does, with leftovers behind the latest tick.
    static int CheckLive(string file, Replay replay)
    {
        byte[] events = Replay.Events(File.ReadAllBytes(file));
        if (!events.AsSpan().StartsWith(Replay.EventsStart)) throw new Exception($"{Path.GetFileName(file)} starts differently.");
        LiveRun live = new();
        // Compare each live update with the finished replay, skipping each squid's first gem skull in spawn order.
        var squids = replay.Enemies.Where(e => e.IsSquid).Select(e => e.Id).ToHashSet();
        int[] farmedAt = [.. replay.Enemies.Where(e => e.IsSkull && e.HasGems && squids.Contains(e.SpawnedBy))
            .GroupBy(e => e.SpawnedBy).SelectMany(group => group.Skip(1))
            .Select(e => e.KilledAt).OfType<int>().Order()];
        int at = 0;
        for (int until = 0; live.Ticks < replay.Ticks.Count;)
        {
            until = Math.Min(until + 13, replay.Ticks.Count);
            while (live.Ticks < until)
            {
                byte[] block = new byte[1 << 14];
                Array.Fill(block, (byte)0x06);
                int size = Math.Min(block.Length, events.Length - at);
                events.AsSpan(at, size).CopyTo(block);
                int read = live.Take(block, until);
                if (read == 0) throw new Exception($"Stuck at tick {live.Ticks} in {Path.GetFileName(file)}.");
                at += read;
            }
            if (live.Farmed != farmedAt.Count(tick => tick < live.Ticks))
                throw new Exception($"Wrong farmed count at tick {live.Ticks} in {Path.GetFileName(file)}.");
        }
        Enemy[] all = [.. replay.Enemies.Where(e => e.Kind == Kind.Gigapede)];
        if (all.Length != live.Gigapedes.Count) throw new Exception($"Wrong number of Gigapedes in {Path.GetFileName(file)}.");
        for (int i = 0; i < all.Length; i++)
        {
            if (Segments.Of(all[i]).Left.Count(left => left == 0) != all[i].Breaks.Count) throw new Exception($"Wrong segments in {Path.GetFileName(file)}.");
            // The moment you die is never a whole tick, so only the finished run has the hits from it.
            all[i].Hits.RemoveAll(hit => hit.Tick >= replay.Ticks.Count);
            Segments whole = Segments.Of(all[i]), pieces = Segments.Of(live.Gigapedes[i]);
            if (!whole.Left.SequenceEqual(pieces.Left) || !whole.Missed.SequenceEqual(pieces.Missed))
                throw new Exception($"Gigapede {i + 1} differs live in {Path.GetFileName(file)}.");
        }
        return all.Length;
    }

    // The bar and its target stay as they are however well it goes. Only blind mode hides the bar.
    static void CheckBarStays()
    {
        foreach (bool blind in new[] { false, true })
        {
            Tracker tracker = new() { Blind = blind };
            View start = tracker.Current;
            float timer = Gun.Idle;
            double now = 0;
            void Step(int shoot, int times = 1)
            {
                for (int i = 0; i < times; i++)
                {
                    timer = Gun.Step(timer, shoot);
                    tracker.Tick(now += Gun.TickMs, 1, timer, shoot);
                    if (tracker.Current.Hidden != blind) throw new Exception($"Wrong bar at {now:0} ms, blind {blind}.");
                }
            }
            Step(Gun.Release);
            Step(0, 2);
            for (int i = 0; i < 40; i++)
            {
                Step(Gun.Hold, 22);
                View v = tracker.Current;
                if ((v.BandFrom, v.BandTo, v.GunFrom, v.GunTo) != (start.BandFrom, start.BandTo, start.BandFrom, start.BandTo)) throw new Exception("The target changed size.");
                Step(Gun.Release);
                Step(0, 2);
            }
            if (tracker.Current.Streak != 41) throw new Exception($"Wrong streak, {tracker.Current.Streak}.");
        }
    }

    // With enemies around, holding on is rapid fire. A shotgun let go just too late is still a miss.
    static void CheckRapidFire()
    {
        foreach (bool fight in new[] { false, true })
        {
            Tracker tracker = new() { InFight = fight };
            int judged = 0;
            tracker.Judged += (_, _, _, _) => judged++;
            float timer = Gun.Idle;
            double now = 0;
            void Step(int shoot, int times = 1)
            {
                for (int i = 0; i < times; i++)
                {
                    timer = Gun.Step(timer, shoot);
                    tracker.Tick(now += Gun.TickMs, 1, timer, shoot);
                }
            }
            void Expect(bool right, string what)
            {
                if (!right) throw new Exception($"Wrong {what}, in a fight {fight}, with {tracker.Current.Word}.");
            }
            void Chain()
            {
                Step(Gun.Release);
                Step(0, 2);
                Step(Gun.Hold, 22);
                Step(Gun.Release);
                Step(0, 2);
            }
            // Streams from the first click on, and one that begins in a streak.
            Step(Gun.Hold, 120);
            Expect(tracker.Current.Result == (fight ? Result.None : Result.TooLate) && (tracker.Current.FillFrom == null) == fight, "stream");
            Step(Gun.Release);
            Step(0, 20);
            Expect(judged == (fight ? 0 : 1), "count after a stream");
            for (int i = 0; i < 3; i++)
            {
                Chain();
                Expect(tracker.Current is { Result: Result.Shotgun, Streak: 2 }, "streak");
                Step(Gun.Hold, 30);
                Expect(tracker.Current.Result == Result.TooLate, "late hold");
                Step(Gun.Hold, 30);
                Expect(tracker.Current.Result == (fight ? Result.None : Result.TooLate), "stream in a streak");
                Step(Gun.Release);
                Expect(tracker.Current.Streak == 0, "streak after a stream");
                Step(0, 20);
            }
            Chain();
            int before = judged;
            Step(Gun.Hold, 30);
            Step(Gun.Release);
            Expect(judged == before + 1 && tracker.Current.Result == Result.TooLate, "late shotgun");
        }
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

    static void CheckFarmedDrawing()
    {
        // Lost and farmed share a column, even beside a wide homing difference.
        Gap gap = new(Gems: 2, Homing: -123, HasHoming: true, Lost: 3, Eaten: 1, Farmed: 18);
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen()) GapWindow.Draw(dc, gap, 3);
        RenderTargetBitmap bitmap = new(690, 138, 288, 288, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        int[] pixels = new int[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        int Left(int color, int row) => Enumerable.Range(0, pixels.Length)
            .Where(i => i / bitmap.PixelWidth / (bitmap.PixelHeight / 2) == row && (pixels[i] & 0xffffff) == color)
            .Select(i => i % bitmap.PixelWidth).DefaultIfEmpty(-1).Min();
        int farmed = Left(0xffd26a, 1);
        if (farmed < 0 || Math.Abs(farmed - Left(0xff5d48, 0)) > 6 || Left(0xff5d48, 1) < 0)
            throw new Exception("Farmed wasn't under lost alongside homing.");
        // With the counts off only the comparison is left.
        Rect Drawn(Gap shown)
        {
            DrawingVisual drawn = new();
            using (DrawingContext dc = drawn.RenderOpen()) GapWindow.Draw(dc, shown, 3);
            return drawn.ContentBounds;
        }
        Gap alone = gap with { Lost = null, Eaten = 0, Farmed = null };
        if (Drawn(alone).IsEmpty || Drawn(alone).Right >= Drawn(gap).Right) throw new Exception("The comparison wasn't drawn by itself.");
    }

    /// <summary>
    /// Checks every pair of the two switches in the normal game with a best run to compare with.
    /// </summary>
    static void CheckSwitches(Pace pace)
    {
        Runs runs = new();
        typeof(Runs).GetField("_pace", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(runs, pace);
        Settings settings = new();
        Controls controls = new(settings, runs, new Tracker(), new HomingTracker());
        Haul haul = new(Time: 1, Gems: 45, Homing: 0, Lost: 3, Eaten: 2, HandGems: 45);
        foreach (bool counts in new[] { true, false })
        {
            foreach (bool best in new[] { true, false })
            {
                (settings.NormalCounts, settings.AgainstBest) = (counts, best);
                Gap? gap = controls.GapFor("normal", haul, 7);
                if ((gap?.Gems != null) != best || gap?.Lost != (counts ? 3 : null) || (gap?.Eaten ?? 0) != (counts ? 2 : 0) || gap?.Farmed != (counts ? 7 : null) || (gap == null) != (!counts && !best))
                    throw new Exception($"Wrong numbers with the counts {counts} and the comparison {best}, {gap}.");
            }
        }
    }

    static void CheckFarmed()
    {
        LiveRun live = new();
        using MemoryStream events = new();
        using BinaryWriter writer = new(events);
        int id = 0;
        int Spawn(byte type, int parent = -1, Kind skull = Kind.Other, byte daggerType = 0)
        {
            writer.Write(Replay.CST_SPAWN);
            writer.Write(type);
            byte[] data = new byte[Replay.SpawnSize[type]];
            BitConverter.TryWriteBytes(data, parent);
            if (type == 1) data[29] = daggerType;
            if (type == 6) data[4] = (byte)skull;
            writer.Write(data);
            return ++id;
        }
        void Hit(int target, byte type)
        {
            int dagger = Spawn(1, daggerType: type);
            writer.Write(Replay.CST_HIT);
            writer.Write(target);
            writer.Write(dagger);
            writer.Write(0);
        }
        void Tick(int expected)
        {
            writer.Write(Replay.CST_TICK);
            writer.Write(new byte[live.Ticks == 0 ? 16 : 12]);
            byte[] block = events.ToArray();
            if (live.Take(block.AsSpan(0, block.Length - 1), live.Ticks + 1) != 0
                || live.Take(block, live.Ticks + 1) != block.Length || live.Farmed != expected)
                throw new Exception($"Expected {expected} farmed at tick {live.Ticks}, got {live.Farmed}.");
            events.SetLength(0);
        }
        int a = Spawn(3), b = Spawn(4);
        Spawn(6, a, Kind.SkullI);
        int first = Spawn(6, a, Kind.SkullII);
        Hit(Spawn(6, b, Kind.SkullIII), 4);
        Hit(Spawn(6, -1, Kind.SkullII), 4);
        Hit(Spawn(6, -1, Kind.SkullII), 4);
        int second = Spawn(6, a, Kind.SkullII);
        for (int i = 0; i < 4; i++) Hit(second, 0);
        Tick(0);
        Hit(second, 0);
        Hit(second, 4);
        Hit(first, 4);
        Tick(1);
        Hit(Spawn(6, b, Kind.SkullIII), 4);
        Hit(Spawn(6, a, Kind.SkullII), 4);
        Tick(3);

        Settings settings = new();
        Controls controls = new(settings, new Runs(), new Tracker(), new HomingTracker());
        Haul haul = new(Time: 114, Gems: 45, Homing: 0, Lost: 3, Eaten: 2, HandGems: 45);
        if (controls.GapFor("normal", haul, live.Farmed) is not { Gems: null, Lost: 3, Eaten: 2, Farmed: 3 }
            || controls.GapFor("normal", haul, null) is not { Farmed: null, Lost: 3 }
            || controls.GapFor("normal", haul, new LiveRun().Farmed)?.Farmed != 0)
            throw new Exception("Wrong count for the live run, missing events or a restart.");
        settings.AgainstBest = false;
        if (controls.GapFor("normal", haul, 3) is not { Gems: null, Lost: 3, Farmed: 3 }) throw new Exception("Turning off the comparison hid the counts.");
        settings.AgainstBest = true;
        settings.NormalCounts = false;
        if (controls.GapFor("normal", haul, 3) != null || controls.GapFor(Arenas.Late, haul, 3) is not { Farmed: null, Lost: 3, Eaten: 2 })
            throw new Exception("Wrong switch for the farmed count.");
        settings.NormalCounts = true;
        if (controls.GapFor(Arenas.Late, haul, 3)?.Farmed != null || controls.GapFor(Arenas.Gigapedes, haul, 3) != null)
            throw new Exception("Farmed appeared outside the normal game.");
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
                foreach (string toggle in new[] { "NormalCounts", "AgainstBest" })
                    if ((((CheckBox)window.FindName(toggle)).Visibility == Visibility.Visible) != (name == "normal")) throw new Exception($"Unexpected {toggle} control for {name}.");
                var blind = (CheckBox)window.FindName("Blind");
                if ((blind.Visibility == Visibility.Visible) != (name is "shotgun" or "homing"))
                    throw new Exception($"Unexpected blind mode control for {name}.");
            }
            // Without the game's file here the trainer would go looking for the real one and install there.
            File.WriteAllBytes(standIn, []);
            if (!settings.FindGame() || settings.GameFolder != game.FullName) throw new Exception("The checks would touch the real game.");
            Controls scrapes = new(settings, new Runs(), new Tracker(), new HomingTracker());
            string shipped = Path.Combine(AppContext.BaseDirectory, "arenas", Arenas.Gigapedes);
            foreach ((int hand, int count, int gap) in new[] { (3, 1, 15), (4, 1, 15), (3, 3, 15), (4, 5, 10), (3, 7, 7), (4, 10, 1), (3, 2, 300) })
            {
                scrapes.ChangeGigapedeHand(hand);
                scrapes.ChangeGigapedes(count, gap);
                if (!Arenas.Use(settings, Arenas.Gigapedes)) throw new Exception("Couldn't install the Gigapedes.");
                window.Update();
                byte[] installed = File.ReadAllBytes(slot);
                string hash = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(installed));
                if (LateStart.GearOf(installed) != new Gear(hand, Gear.CST_NO_GEMS) || ((RadioButton)window.FindName($"Level{hand}")).IsChecked != true || LateStart.StartOf(installed) != 0 || title.Text != "GIGAPEDE SCRAPES" || !Arenas.IsLatest(settings, hash))
                    throw new Exception($"Wrong Gigapede scrapes , {count} at {gap}.");
                // Waves of that many together, one after the other for as long as anyone lasts.
                var coming = LateStart.Schedule(installed).Where(e => e.At < 1400).ToArray();
                int due = ((1400 - 3 - 1) / gap + 1) * count;
                if (coming.Length != due || coming.Where((e, i) => e.Enemy != 5 || Math.Abs(e.At - 3 - i / count * gap) > .01).Any())
                    throw new Exception($"Expected {due} Gigapedes, {count} every {gap} seconds, got {coming.Length}.");
                scrapes.ChangeGigapedeHand(7 - hand);
                if (Arenas.IsLatest(settings, hash)) throw new Exception("A changed hand didn't ask for a restart.");
                scrapes.ChangeGigapedeHand(hand);
                scrapes.ChangeGigapedes(count == 1 ? 2 : 1, gap);
                if (Arenas.IsLatest(settings, hash)) throw new Exception("Changed Gigapedes didn't ask for a restart.");
                if (File.ReadAllBytes(slot).SequenceEqual(installed)) throw new Exception("Changed Gigapedes weren't installed.");
            }
            // Gigapedes from an older version are replaced at the start, and nothing else is.
            File.WriteAllBytes(slot, LateStart.WithGear(File.ReadAllBytes(shipped), new Gear(3, 100)));
            if (!Arenas.RenewGigapedes(settings) || LateStart.GearOf(File.ReadAllBytes(slot)) != new Gear(3, Gear.CST_NO_GEMS)) throw new Exception("Old Gigapedes stayed.");
            byte[] shotgun = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "arenas", "shotgun"));
            File.WriteAllBytes(slot, shotgun);
            if (!Arenas.RenewGigapedes(settings) || !File.ReadAllBytes(slot).SequenceEqual(shotgun)) throw new Exception("Another arena was replaced.");
            Arenas.Use(settings, Arenas.Gigapedes);
            scrapes.ChangeGigapedes(-4, 0);
            if (scrapes.GigapedesAtOnce != 1 || scrapes.GigapedeGap != 1) throw new Exception("Impossible Gigapedes were accepted.");
            // Without gems the hand stays level 3 and never holds homing.
            (int[] none, int? levelFour) = Timeline.HomingOver([0, 200, 5000], [0, 0, 6000], new Gear(3, Gear.CST_NO_GEMS));
            if (none.Any(n => n != 0) || levelFour != null) throw new Exception("A hand without gems got homing.");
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
                // Blind mode only shows in a late start that has the bar.
                foreach (bool bar in new[] { true, false })
                {
                    var show = (CheckBox)window.FindName("LateShotgun");
                    show.IsChecked = bar;
                    show.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    if (settings.LateShotgun != bar || ((CheckBox)window.FindName("Blind")).Visibility == Visibility.Visible != bar
                        || ((CheckBox)window.FindName("HomingHarder")).Visibility == Visibility.Visible)
                        throw new Exception("Wrong switches for the shotgun bar in a late start.");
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
        View shot = Release(22);
        if (shot.Result != Result.Shotgun
            || Release(15).Result != Result.TooEarly || Release(29).Result != Result.TooLate)
            throw new Exception("Wrong release feedback.");
        if (GoldPixels(shot) == 0 || GoldPixels(shot with { Hidden = true }) != 0 || GoldPixels(new HomingTracker().Current) == 0)
            throw new Exception("Unexpected target visibility.");
        CheckBarStays();
        CheckRapidFire();
        CheckFarmedDrawing();
        CheckFarmed();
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

        CheckSegments();
        Console.WriteLine("Gigapede segments passed.");

        if (args.Length == 0) return;
        int phases = 0, gigapedes = 0;
        foreach (string file in Directory.EnumerateFiles(args[0], "*.ddreplay"))
        {
            Replay replay = new(File.ReadAllBytes(file));
            // The leaderboard's copy of a run is written differently and is never the run in play.
            if (replay.Player == null) gigapedes += CheckLive(file, new Replay(File.ReadAllBytes(file)));
            if (replay.Player == null && Arenas.NameOf(replay.Arena) != "normal") continue;
            Pace pace = Pace.Of(replay);
            CheckSwitches(pace);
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
        if (gigapedes == 0) throw new Exception("No Gigapedes found.");
        Console.WriteLine($"Read {gigapedes} Gigapedes live.");
        if (phases == 0) throw new Exception("No comparable normal runs found.");
        Console.WriteLine($"Checked {phases} replay phases.");
    }
}
