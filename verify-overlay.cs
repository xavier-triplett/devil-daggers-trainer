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

    [STAThread]
    static void Main(string[] args)
    {
        Round CrowdRound(int band)
        {
            double[] time = new double[Round.CST_CROWDS];
            time[band] = 30;
            return new Round(.186, time, new double[9], new double[9], new double[9]);
        }
        double[] scores = Aim.Scores([CrowdRound(1), CrowdRound(5)]);
        if (!(scores[0] > scores[1]) || Math.Abs(scores.Sum()) > .000001)
            throw new Exception("Keeping fewer skulls alive should improve the centered score.");
        string config = LookSpeed.ConfigFile;
        string fixture = Path.GetTempFileName();
        try
        {
            byte[] bytes = new byte[64];
            ":hx:cf:"u8.CopyTo(bytes);
            BitConverter.GetBytes(.237f).CopyTo(bytes, 11);
            File.WriteAllBytes(fixture, bytes);
            LookSpeed.ConfigFile = fixture;
            float? saved = new SpeedTest().SavedBaseline();
            if (saved != .237f || !File.ReadAllBytes(fixture).SequenceEqual(bytes))
                throw new Exception("Quick Aim failed to load the saved setting unchanged.");
        }
        finally
        {
            LookSpeed.ConfigFile = config;
            File.Delete(fixture);
        }
        foreach (double winner in new[] { 0, .85, 1, 1.15 })
        {
            AimDrill drill = new(.186);
            drill.Move(100, -50);
            if (Math.Abs(drill.Aim.X - .1116 * drill.Factor) > .000001) throw new Exception("Incorrect mouse gain.");
            drill.RestartRound();
            if (drill.Aim != default) throw new Exception("Aim did not reset.");
            for (int round = 0; round < 6; round++)
            {
                for (int wave = 0; wave < 5; wave++)
                {
                    double time = wave * 2 + (drill.Factor == winner ? .2 : .9);
                    drill.Update(time);
                    if (drill.Targets.Count != 3) throw new Exception("Incorrect wave.");
                    for (int i = 0; i < 3; i++)
                    {
                        var delta = (drill.Targets[0] - drill.Aim) / (.006 * drill.Baseline * drill.Factor);
                        drill.Move((int)Math.Round(delta.X), (int)Math.Round(delta.Y));
                        drill.Fire(time);
                    }
                }
                drill.Update(10);
            }
            var rows = drill.Results();
            if (!drill.Finished || rows.Any(r => r.Hits != 30) || AimDrill.Clear(rows) != (winner != 0)
                || winner != 0 && rows[0].Factor != winner)
                throw new Exception("Incorrect native drill recommendation.");
        }
        View clean = Release(22), outside = Release(24);
        if (clean.Result != Result.Shotgun || outside.Result != Result.Shotgun || clean.Detail == outside.Detail
            || Release(15).Result != Result.TooEarly || Release(29).Result != Result.TooLate)
            throw new Exception("Release feedback did not distinguish a narrow target miss from a failed shot.");
        if (GoldPixels(clean) == 0 || GoldPixels(clean with { Hidden = true }) != 0 || GoldPixels(new HomingTracker().Current) == 0)
            throw new Exception("Unexpected target visibility.");
        Console.WriteLine("Shotgun, homing and blind HUD checks passed.");

        if (args.Length == 0) return;
        int phases = 0;
        foreach (string file in Directory.EnumerateFiles(args[0], "*.ddreplay"))
        {
            Replay replay = new(File.ReadAllBytes(file));
            if (replay.Player == null && Arenas.NameOf(replay.Arena) != "normal") continue;
            Report run = Coach.Study(replay, "normal");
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
