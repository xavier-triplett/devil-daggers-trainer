using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DevilDaggersTrainer;

// What the coach has to say after a run.
public sealed record Card(string Title, string Text);

// Draws the bar, the result, the streak and the recent results.
public sealed class Panel
{
    public const double PanelWidth = 460, PanelHeight = 116;
    public const double BarMiddle = BarTop + BarHeight / 2;
    private const double Pad = 18, BarTop = 45, BarHeight = 28, NumberWidth = 84;
    public const double FlashMs = 600;

    private static readonly Brush Ink = Solid("#fff8ed"), Muted = Solid("#c9c1bb"), Hot = Solid("#ff915b"),
        Good = Solid("#87e9bb"), Early = Solid("#ffc86b"), Bad = Solid("#ff7d6e"),
        Back = Solid("#d9141214"), Track = Solid("#f20a090a"), Zone = Solid("#5087e9bb"), ZoneLive = Solid("#a087e9bb"), GunZone = Solid("#2087e9bb"), Loose = Solid("#7087e9bb");
    private static readonly Pen Edge = Line("#26ffffff", 1), GoodEdge = Line("#87e9bb", 2), BadRing = Line("#ff7d6e", 2);
    private static readonly Typeface Text = new("Segoe UI"), Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public View? View;
    public string? Notice;
    public Card? Card;
    public double Now;          // the moment the picture will be seen
    private double _scale = 1;

    public void Draw(DrawingContext dc, double scale)
    {
        _scale = scale;
        dc.DrawRoundedRectangle(Back, Edge, new Rect(.5, .5, PanelWidth - 1, PanelHeight - 1), 14, 14);
        if (Notice != null)
        {
            FormattedText notice = Words(Notice, 16, Text, Ink);
            notice.MaxTextWidth = PanelWidth - 2 * Pad;
            notice.TextAlignment = TextAlignment.Center;
            dc.DrawText(notice, new Point(Pad, (PanelHeight - notice.Height) / 2));
            return;
        }
        if (Card is { } card)
        {
            FormattedText title = Words(card.Title, 22, Bold, Hot), text = Words(card.Text, 14.5, Text, Ink);
            text.MaxTextWidth = PanelWidth - 2 * Pad;
            text.MaxLineCount = 3;
            dc.DrawText(title, new Point(Pad, 11));
            dc.DrawText(text, new Point(Pad, 46));
            return;
        }
        if (View is not { } v) return;

        double left = Pad;
        if (v.Number > 0)
        {
            DrawNumber(dc, v);
            left += NumberWidth + 16;
        }
        FormattedText word = Words(v.Word, 23, Bold, Tone(v.Result));
        dc.DrawText(word, new Point(left, 8));
        FormattedText detail = Words(v.Detail, 14, Text, Muted);
        dc.DrawText(detail, new Point(PanelWidth - Pad - detail.Width, 8 + word.Baseline - detail.Baseline));

        Rect track = new(left, BarTop, PanelWidth - Pad - left, BarHeight);
        Geometry clip = new RectangleGeometry(track, 8, 8);
        dc.DrawRoundedRectangle(Track, Edge, track, 8, 8);
        dc.PushClip(clip);
        double? fill = v.FillFrom is { } from ? (Now - from) / v.BarMs : v.FillAt;
        bool moving = v.FillFrom != null, inside = fill >= v.BandFrom && fill < v.BandTo;
        if (v.Hidden)
        {
            dc.Pop();
            FormattedText blind = Words(v.Number > 0 ? $"Let out {v.Number} without the bar" : "Shotgun without the bar", 14, Text, Muted);
            dc.DrawText(blind, new Point(track.X + (track.Width - blind.Width) / 2, track.Y + (track.Height - blind.Height) / 2));
            DrawStats(dc, v, left);
            return;
        }
        if (v.BandTo - v.BandFrom < v.GunTo - v.GunFrom)
            dc.DrawRectangle(GunZone, null, new Rect(track.X + v.GunFrom * track.Width, track.Y, (v.GunTo - v.GunFrom) * track.Width, track.Height));
        Rect zone = new(track.X + v.BandFrom * track.Width, track.Y, (v.BandTo - v.BandFrom) * track.Width, track.Height);
        dc.DrawRectangle(moving && inside ? ZoneLive : Zone, null, zone);
        dc.DrawLine(GoodEdge, zone.TopLeft, zone.BottomLeft);
        dc.DrawLine(GoodEdge, zone.TopRight, zone.BottomRight);
        if (fill is { } f)
        {
            f = System.Math.Clamp(f, 0, 1);
            // The line is drawn slightly ahead, so it can pass the green just after a good release.
            // It only turns red once the gun itself has gone over.
            bool over = v.FillResult == Result.TooLate;
            Brush color = !moving || over ? Tone(v.FillResult) : f >= v.GunFrom ? Good : Hot;
            Rect done = new(track.X, track.Y, f * track.Width, track.Height);
            dc.PushOpacity(.45);
            dc.DrawRectangle(color, null, done);
            dc.Pop();
            dc.DrawRectangle(moving ? Ink : color, null, new Rect(System.Math.Max(track.X, done.Right - 3), track.Y, 3, track.Height));
        }
        foreach (BarMark mark in v.Marks)
        {
            dc.DrawRectangle(Tone(mark.Result), null, new Rect(track.X + mark.At * track.Width - 1, track.Bottom - 8, 2, 8));
        }
        dc.Pop();
        DrawStats(dc, v, left);
    }

    // The homing number to match. A new one lights up for a moment.
    private void DrawNumber(DrawingContext dc, View v)
    {
        Rect box = new(Pad, 14, NumberWidth, PanelHeight - 28);
        dc.DrawRoundedRectangle(Track, Edge, box, 10, 10);
        double lit = 1 - (Now - v.NumberAt) / FlashMs;
        if (lit > 0)
        {
            dc.PushOpacity(System.Math.Min(1, lit));
            dc.DrawRoundedRectangle(Hot, null, box, 10, 10);
            dc.Pop();
        }
        FormattedText number = Words(v.Number.ToString(CultureInfo.InvariantCulture), 46, Bold, Ink);
        dc.DrawText(number, new Point(box.X + (box.Width - number.Width) / 2, box.Y + (box.Height - number.Height) / 2 - 2));
    }

    private void DrawStats(DrawingContext dc, View v, double x)
    {
        string level = v.Level == 0 ? "" : v.Level.ToString(CultureInfo.InvariantCulture), off = v.Off?.ToString("0.0", CultureInfo.InvariantCulture) ?? "";
        foreach ((string label, string value) in new[] { ("Streak", v.Streak.ToString(CultureInfo.InvariantCulture)), ("Best", v.Best.ToString(CultureInfo.InvariantCulture)), ("Level", level), ("Off by", off) })
        {
            if (value == "") continue;
            FormattedText name = Words(label, 14, Text, Muted), number = Words(value, 17, Bold, Ink);
            dc.DrawText(name, new Point(x, 82));
            dc.DrawText(number, new Point(x + name.Width + 6, 82 + name.Baseline - number.Baseline));
            x += name.Width + number.Width + (v.Number > 0 ? 18 : 24);
        }
        for (int i = 0; i < v.History.Length; i++)
        {
            Point center = new(PanelWidth - Pad - 5 - (v.History.Length - 1 - i) * 15, 93);
            (Result result, bool loose) = (v.History[i].Result, v.History[i].Loose);
            if (result == Result.TooSlow) dc.DrawEllipse(null, BadRing, center, 4, 4);
            else dc.DrawEllipse(loose ? Loose : Tone(result), null, center, 5, 5);
        }
    }

    private static Brush Tone(Result result) => result switch
    {
        Result.Shotgun => Good,
        Result.TooEarly => Early,
        Result.TooLate or Result.TooSlow => Bad,
        _ => Ink,
    };

    private FormattedText Words(string text, double size, Typeface face, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, _scale);

    private static Brush Solid(string color)
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(string color, double width)
    {
        Pen pen = new(Solid(color), width);
        pen.Freeze();
        return pen;
    }
}
