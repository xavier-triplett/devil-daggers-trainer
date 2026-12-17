using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace DevilDaggersTrainer;

// A see-through picture above the game. Clicks go through it and it never takes focus.
//
// It is painted by hand, once for every time Windows redraws the screen. A see-through WPF
// window shows up almost three redraws late. The green is only nine game ticks wide, so
// anyone letting go by eye would miss it.
public sealed class OverlayWindow : Forms.NativeWindow, IDisposable
{
    // How long before a redraw to start painting, in ms. Below about 8 the picture can miss that redraw.
    private const double HeadStart = 12;

    private readonly ScreenClock _clock = new();
    private volatile string? _notice;
    private volatile Card? _card;
    private volatile bool _visible, _closing;
    private double _scale = 1, _down = .65;

    public Func<View?> Source = () => null;
    public string? Notice { get => _notice; set => _notice = value; }
    public Card? Card { get => _card; set => _card = value; }
    public bool IsVisible => _visible;

    public OverlayWindow()
    {
        const int popup = unchecked((int)0x80000000);
        const int topmost = 8, transparent = 0x20, toolWindow = 0x80, layered = 0x80000, noActivate = 0x08000000;
        CreateHandle(new Forms.CreateParams { Caption = "Devil Daggers Trainer overlay", Style = popup, ExStyle = topmost | transparent | toolWindow | layered | noActivate });
        Thread painter = new(Paint) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        painter.SetApartmentState(ApartmentState.STA);
        painter.Start();
    }

    public void Dispose()
    {
        _closing = true;
        _clock.Dispose();
        DestroyHandle();
    }

    public void Show()
    {
        _visible = true;
        ShowWindow(Handle, 4); // without taking focus
    }

    public void Hide()
    {
        _visible = false;
        ShowWindow(Handle, 0);
    }

    // Centered in the area, a little below the crosshair unless told otherwise, and above every other window.
    public void PlaceOver(Win32.Rect area, double down = .64)
    {
        double scale = GetDpiForWindow(Handle) / 96.0;
        int width = (int)(Panel.PanelWidth * scale);
        int x = area.Left + (area.Right - area.Left - width) / 2, y = area.Top + (int)((area.Bottom - area.Top) * down);
        // In a small window the panel would otherwise hang off the bottom.
        y = Math.Min(y, area.Bottom - (int)((Panel.PanelHeight + 14) * scale));
        const uint noSize = 1, noActivate = 0x10, noOwnerOrder = 0x200;
        SetWindowPos(Handle, -1, x, y, 0, 0, noSize | noActivate | noOwnerOrder);

        Forms.Screen screen = Forms.Screen.FromHandle(Handle);
        _clock.Follow(screen.DeviceName);
        Volatile.Write(ref _down, Math.Clamp((y + Panel.BarMiddle * scale - screen.Bounds.Top) / screen.Bounds.Height, 0, 1));
        Volatile.Write(ref _scale, scale);
    }

    private void Paint()
    {
        Panel panel = new();
        Picture? picture = null;
        View? painted = null;
        string? noticePainted = null;
        Card? cardPainted = null;
        Win32.Sleeper sleeper = new();
        while (!_closing)
        {
            if (_visible)
            {
                _clock.WaitForRedraw();
                sleeper.Wait(Math.Max(0, _clock.RedrawEvery - HeadStart));
            }
            else Thread.Sleep(50);

            View? view = Source();
            string? notice = _notice;
            Card? card = _card;
            double scale = Volatile.Read(ref _scale);
            bool same = ReferenceEquals(view, painted) && notice == noticePainted && ReferenceEquals(card, cardPainted) && picture?.Scale == scale;
            bool flashing = view is { Number: > 0 } && Game.Now < view.NumberAt + Panel.FlashMs + 50;
            if (same && ((view?.FillFrom == null && !flashing) || card != null)) continue;
            (painted, noticePainted, cardPainted) = (view, notice, card);

            if (picture?.Scale != scale)
            {
                picture?.Dispose();
                picture = new Picture(scale);
            }
            panel.View = view;
            panel.Notice = notice;
            panel.Card = card;
            // The moving line goes where the hold will be when this picture can be seen.
            panel.Now = _clock.NextVisible(Volatile.Read(ref _down));
            picture.Show(Handle, panel);
        }
        picture?.Dispose();
    }

    // The painted panel, in the form Windows wants for a see-through window.
    private sealed class Picture : IDisposable
    {
        private readonly int _width, _height;
        private readonly RenderTargetBitmap _bitmap;
        private readonly DrawingVisual _visual = new();
        private readonly nint _dc, _section, _pixels, _before;

        public double Scale { get; }

        public Picture(double scale)
        {
            Scale = scale;
            (_width, _height) = ((int)Math.Ceiling(Panel.PanelWidth * scale), (int)Math.Ceiling(Panel.PanelHeight * scale));
            _bitmap = new RenderTargetBitmap(_width, _height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            BitmapInfo info = new() { Size = 40, Width = _width, Height = -_height, Planes = 1, BitCount = 32 };
            _dc = CreateCompatibleDC(0);
            _section = CreateDIBSection(_dc, in info, 0, out _pixels, 0, 0);
            _before = SelectObject(_dc, _section);
        }

        public void Show(nint window, Panel panel)
        {
            using (DrawingContext dc = _visual.RenderOpen()) panel.Draw(dc, Scale);
            _bitmap.Clear();
            _bitmap.Render(_visual);
            _bitmap.CopyPixels(new Int32Rect(0, 0, _width, _height), _pixels, _width * _height * 4, _width * 4);
            Size size = new() { Width = _width, Height = _height };
            Point from = default;
            Blend blend = new() { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(window, 0, 0, in size, _dc, in from, 0, in blend, 2);
        }

        public void Dispose()
        {
            SelectObject(_dc, _before);
            DeleteObject(_section);
            DeleteDC(_dc);
        }

        [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct Blend { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important, Colors;
        }

        [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
        [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint pixels, nint file, uint offset);
        [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint item);
        [DllImport("gdi32")] private static extern bool DeleteObject(nint item);
        [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
        [DllImport("user32")] private static extern bool UpdateLayeredWindow(nint window, nint screen, nint to, in Size size, nint dc, in Point from, uint key, in Blend blend, uint flags);
    }

    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
