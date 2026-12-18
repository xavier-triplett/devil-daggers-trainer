using System;
using System.Runtime.InteropServices;
using System.Threading;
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
        CreateHandle(LayeredPicture.ClickThrough("Devil Daggers Trainer overlay"));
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
        LayeredPicture? picture = null;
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
                picture = new LayeredPicture(Panel.PanelWidth, Panel.PanelHeight, scale);
            }
            panel.View = view;
            panel.Notice = notice;
            panel.Card = card;
            // The moving line goes where the hold will be when this picture can be seen.
            panel.Now = _clock.NextVisible(Volatile.Read(ref _down));
            picture.Show(Handle, dc => panel.Draw(dc, scale));
        }
        picture?.Dispose();
    }

    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
