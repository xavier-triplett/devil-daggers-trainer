using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MouseCursor = System.Windows.Forms.Cursor;

namespace DevilDaggersTrainer;

public sealed class AimWindow : Window
{
    private readonly Stopwatch _clock = new();
    private readonly StackPanel _menu = new() { Width = 510, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _heading = new() { FontSize = 34, FontWeight = FontWeights.Bold };
    private readonly TextBlock _details = new() { FontSize = 17, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,18,0,24) };
    private readonly Button _start = new() { Padding = new Thickness(18,10,18,10), FontSize = 16 };
    private readonly Field _field = new() { Visibility = Visibility.Collapsed };
    private AimDrill _drill;
    private bool _playing;
    private System.Drawing.Point _previous;
    private HwndSource? _source;

    public AimWindow(double speed)
    {
        _drill = new(speed);
        Title = "Quick Aim";
        Width = 940;
        Height = 660;
        MinWidth = 600;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(18,15,16));
        Foreground = Brushes.AntiqueWhite;
        _menu.Children.Add(new TextBlock { Text = $"QUICK AIM     /     SAVED SPEED  {speed:0.######}", Foreground = Brushes.Coral, Margin = new Thickness(0,0,0,12) });
        _menu.Children.Add(_heading);
        _menu.Children.Add(_details);
        _start.Background = Brushes.Coral;
        _start.BorderThickness = new Thickness(0);
        _start.Click += (_, _) => Begin();
        _menu.Children.Add(_start);
        Button back = new() { Content = "Back to trainer", Padding = new Thickness(8), Margin = new Thickness(0,10,0,0) };
        back.Click += (_, _) => Close();
        _menu.Children.Add(back);
        Content = new Grid { Children = { _field, _menu } };
        _heading.Text = "Find your flick speed";
        _details.Text = "Move the white crosshair onto the orange targets and click. Three appear every two seconds. Clear them quickly and avoid misses.\n\nSix blind rounds test three speeds twice. Press Esc to pause. Your game settings stay unchanged.";
        _start.Content = "Start 60-second test";
        Deactivated += (_, _) => Pause();
        Closed += (_, _) => Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_playing) Pause();
            else Close();
        };
    }

    private void Begin()
    {
        if (_playing || !IsActive) return;
        _source = (HwndSource)PresentationSource.FromVisual(this);
        if (!RegisterRawInputDevices([new Device { Page = 1, Usage = 2, Target = _source.Handle }], 1, (uint)Marshal.SizeOf<Device>()))
        {
            _details.Text = "Windows could not enable raw mouse input. Close the drill and try again.";
            return;
        }
        if (_drill.Finished) _drill = new(_drill.Baseline);
        _drill.RestartRound();
        _source.AddHook(Input);
        _playing = true;
        _menu.Visibility = Visibility.Collapsed;
        _field.Visibility = Visibility.Visible;
        Cursor = Cursors.None;
        _previous = MouseCursor.Position;
        Point center = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
        MouseCursor.Clip = new System.Drawing.Rectangle((int)center.X, (int)center.Y, 1, 1);
        _clock.Restart();
        CompositionTarget.Rendering += Render;
    }

    private void Stop()
    {
        if (!_playing) return;
        _playing = false;
        CompositionTarget.Rendering -= Render;
        _source?.RemoveHook(Input);
        RegisterRawInputDevices([new Device { Page = 1, Usage = 2, Flags = 1 }], 1, (uint)Marshal.SizeOf<Device>());
        MouseCursor.Clip = System.Drawing.Rectangle.Empty;
        MouseCursor.Position = _previous;
        Cursor = Cursors.Arrow;
        _field.Visibility = Visibility.Collapsed;
        _menu.Visibility = Visibility.Visible;
    }

    private void Pause()
    {
        if (!_playing) return;
        Stop();
        _heading.Text = "Paused";
        _details.Text = $"Resume to retry round {_drill.Round + 1} of 6. Completed rounds are saved for this test.";
        _start.Content = "Resume";
    }

    private void Finish()
    {
        Stop();
        var rows = _drill.Results();
        _heading.Text = !AimDrill.Clear(rows) ? "No clear winner" : rows[0].Factor == 1
            ? "Keep your current speed" : $"Try {_drill.Baseline * rows[0].Factor:0.#####}";
        _details.FontFamily = new FontFamily("Consolas");
        _details.Text = "Speed    Hits    Misses    Avg alive   Score\n";
        foreach (var r in rows)
            _details.Text += $"{r.Factor*100,4:0}%   {r.Hits,2}/30   {r.Misses,5}       {r.AverageAlive,4:0.00}    {r.Score,5:0.0}\n";
        _details.Text += "\nA faster clear earns more points. Each miss costs half a point. Your game settings are unchanged.";
        _start.Content = "Run again";
    }

    private double Advance()
    {
        double time = _clock.Elapsed.TotalSeconds - 1;
        _drill.Update(time);
        if (time < 10) return time;
        if (_drill.Finished) Finish();
        else _clock.Restart();
        return -1;
    }

    private void Render(object? sender, EventArgs args)
    {
        if (!_playing) return;
        double time = Advance();
        if (_playing) _field.Draw(_drill, time);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public nint Target; }

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern unsafe uint GetRawInputData(nint handle, uint command, byte* data, ref uint size, uint header);

    private unsafe nint Input(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0xff || !_playing) return 0;
        uint header = (uint)(8 + 2 * IntPtr.Size);
        uint size = header + 24;
        byte* packet = stackalloc byte[(int)size];
        if (GetRawInputData(l, 0x10000003, packet, ref size, header) != header + 24 || *(uint*)packet != 0) return 0;
        byte* mouse = packet + header;
        double time = Advance();
        if (time < 0 || (*mouse & 1) != 0) return 0;
        _drill.Move(*(int*)(mouse + 12), *(int*)(mouse + 16));
        if ((*(ushort*)(mouse + 4) & 1) != 0) _drill.Fire(time);
        return 0;
    }

    private sealed class Field : FrameworkElement
    {
        private AimDrill? _session;
        private double _time;

        public void Draw(AimDrill session, double time)
        {
            _session = session;
            _time = time;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_session is not { Finished: false } d) return;
            double x = ActualWidth / 2, y = ActualHeight / 2;
            double scale = Math.Min(ActualWidth / 2.1, (ActualHeight - 84) / 2);
            double radius = AimDrill.Radius * scale;
            foreach (Point p in d.Targets)
                dc.DrawEllipse(Brushes.Coral, null, new Point(x + p.X * scale, y + p.Y * scale), radius, radius);
            Point cursor = new(x + d.Aim.X * scale, y + d.Aim.Y * scale);
            dc.DrawRectangle(Brushes.White, null, new Rect(cursor.X - 7, cursor.Y - 1, 14, 2));
            dc.DrawRectangle(Brushes.White, null, new Rect(cursor.X - 1, cursor.Y - 7, 2, 14));
            string status = _time < 0 ? "READY" : $"{Math.Ceiling(10-_time)}s     {d.Targets.Count} LEFT";
            FormattedText label = new($"ROUND {d.Round+1}/6     {status}", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Consolas"), 17, Brushes.AntiqueWhite, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(x-label.Width/2, 12));
            if (_time >= 0) dc.DrawRectangle(Brushes.Coral, null, new Rect(x-scale, ActualHeight-16, scale*(2-_time%2), 3));
        }
    }
}
