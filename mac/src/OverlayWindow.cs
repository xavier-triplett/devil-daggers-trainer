// The panel under the crosshair, painted once for every time the screen refreshes, on its own thread.
// A window drawn by the interface library would show up later, and anyone letting go by eye would miss
// the green, which is only nine game ticks wide.
using System;
using System.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// Shows the bars, a notice or what the coach has to say above the game.
/// </summary>
public sealed class OverlayWindow : IDisposable
{
    private readonly ClickThroughWindow _window = new();
    private readonly ScreenClock _clock = new();
    private readonly Thread _painter;
    private volatile String? _notice;
    private volatile Card? _card;
    private volatile Boolean _visible, _closing;
    private Double _scale = 2, _down = .65;

    public Func<View?> Source = () => null;
    public String? Notice { get => _notice; set => _notice = value; }
    public Card? Card { get => _card; set => _card = value; }
    public Boolean IsVisible => _visible;

    /// <summary>
    /// Makes the window, hidden.
    /// </summary>
    public OverlayWindow()
    {
        _painter = new Thread(Paint) { IsBackground = true };
        _painter.Start();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _closing = true;
        _painter.Join();
        _clock.Dispose();
        _window.Dispose();
    }

    /// <summary>
    /// Shows the window centered in an area.
    /// </summary>
    /// <param name="area">The inside of the game's window, or a screen.</param>
    /// <param name="down">How far down to put it, 0 to 1.</param>
    public void ShowOver(Area area, Double down)
    {
        const Double CST_MARGIN = 14;
        // In a small window the panel would otherwise hang off the bottom.
        Double top = Math.Min(area.Top + area.Height * down, area.Bottom - Panel.PanelHeight - CST_MARGIN);
        Double left = area.Left + (area.Width - Panel.PanelWidth) / 2;
        Area place = new(Math.Round(left), Math.Round(top), Panel.PanelWidth, Panel.PanelHeight);
        Display screen = Mac.DisplayOf(place);
        _clock.Follow(screen.Id);
        Volatile.Write(ref _down, Math.Clamp((place.Top + Panel.BarMiddle - screen.Area.Top) / screen.Area.Height, 0, 1));
        Volatile.Write(ref _scale, screen.Scale);
        _window.Place(place);
        _window.Show();
        _visible = true;
    }

    /// <summary>
    /// Hides the window.
    /// </summary>
    public void Hide()
    {
        if (!_visible)
        {
            return;
        }
        _visible = false;
        _window.Hide();
        _clock.Rest();
    }

    private void Paint()
    {
        const Int32 CST_HIDDEN_MS = 50;
        Mac.RunFirst();
        Panel panel = new();
        Picture? picture = null;
        View? painted = null;
        String? noticePainted = null;
        Card? cardPainted = null;
        while (!_closing)
        {
            if (_visible)
            {
                _clock.WaitForRefresh();
            }
            else
            {
                Thread.Sleep(CST_HIDDEN_MS);
            }
            View? view = Source();
            String? notice = _notice;
            Card? card = _card;
            Double scale = Volatile.Read(ref _scale);
            Boolean same = ReferenceEquals(view, painted) && notice == noticePainted && ReferenceEquals(card, cardPainted) && picture?.Scale == scale;
            Boolean flashing = view is { Number: > 0 } && Game.Now < view.NumberAt + Panel.FlashMs + CST_HIDDEN_MS;
            Boolean moving = (view?.FillFrom != null || flashing) && card == null;
            if (same && !moving)
            {
                continue;
            }
            (painted, noticePainted, cardPainted) = (view, notice, card);
            if (picture?.Scale != scale)
            {
                picture?.Dispose();
                picture = new Picture(Panel.PanelWidth, Panel.PanelHeight, scale);
            }
            panel.View = view;
            panel.Notice = notice;
            panel.Card = card;
            // The moving line goes where the hold will be when this picture can be seen.
            panel.Now = _clock.NextVisible(Volatile.Read(ref _down));
            picture.Draw(panel.Draw);
            _window.Paint(picture.Bitmap);
        }
        picture?.Dispose();
    }
}
