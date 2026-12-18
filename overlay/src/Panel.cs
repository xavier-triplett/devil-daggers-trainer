using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DevilDaggersTrainer;

// What the coach has to say after a run.
public sealed record Card(string Title, string Text);

// Keep the timing line at BarMiddle. OverlayWindow uses it to predict when the screen will redraw.
public sealed class Panel
{
    public const double PanelWidth = 460, PanelHeight = 116, BarMiddle = 59;
    public const double FlashMs = 600;
    private const double Center = PanelWidth / 2, Width = 324, Left = Center - Width / 2;
    private const double Top = BarMiddle - 10, Height = 20;

    private static readonly Brush Ink = Solid("#ffe9c6"), Hot = Solid("#ffa16a"), Bad = Solid("#ff835a"),
        Back = Solid("#ed100b09"), Track = Solid("#493b30"), Window = Solid("#986922"), Target = Solid("#ffce3e");
    private static readonly Pen Outline = Line("#000000", 1), Edge = Line("#7a4026", 1), Tick = Line("#c7ac91", 1), DarkTick = Line("#442508", 1);
    private static readonly Typeface Text = new("Georgia"), Bold = new(new FontFamily("Georgia"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Geometry Diamond = Shape("M0,-7 L7,0 0,7 -7,0 Z");
    private static readonly Geometry Pointer = Shape("M-6,-18 H6 L2,-12 V17 H-2 V-12 Z");

    public View? View;
    public string? Notice;
    public Card? Card;
    public double Now;
    private double _scale = 1;

    public void Draw(DrawingContext dc, double scale)
    {
        _scale = scale;
        if (Notice != null || Card != null)
        {
            DrawMessage(dc, Notice ?? Card!.Text, Notice == null ? Card?.Title : null);
            return;
        }
        if (View is not { } v) return;

        bool homing = v.Number > 0;
        string title = homing ? $"HOMING  ·  {v.Number}" : v.Word.ToUpperInvariant();
        Brush color = homing ? (Now < v.NumberAt + FlashMs ? Hot : Ink)
            : v.Result is Result.TooEarly or Result.TooLate or Result.TooSlow ? Bad : Ink;
        Caption(dc, title, v.Hidden ? 42 : 27, homing ? 22 : 18, color);

        if (!v.Hidden) DrawGauge(dc, v);

        // The next homing target may already differ from the number just released.
        string detail = v.Detail;
        if (homing) detail = v.Result == Result.None ? v.Word : $"{v.Word}  ·  {detail}";
        if (detail.Length == 0) detail = $"Streak  {v.Streak}    ·    Best  {v.Best}";
        Caption(dc, detail, v.Hidden ? 72 : 91, 15, Ink);
    }

    private void DrawGauge(DrawingContext dc, View v)
    {
        dc.DrawRectangle(Brushes.Black, null, new Rect(Left - 2, Top - 2, Width + 4, Height + 4));
        dc.DrawRectangle(Track, null, new Rect(Left, Top, Width, Height));
        // The darker band still fires a shotgun (or releases within one of the requested count).
        dc.DrawRectangle(Window, null, new Rect(Left + Width * v.GunFrom, Top, Width * (v.GunTo - v.GunFrom), Height));
        dc.DrawRectangle(Target, null, new Rect(Left + Width * v.BandFrom, Top, Width * (v.BandTo - v.BandFrom), Height));
        int ticks = (int)Math.Round(v.BarMs / Gun.TickMs);
        for (int i = 1; i < ticks; i++)
        {
            double at = (double)i / ticks, x = Left + Width * at;
            Pen pen = at >= v.GunFrom && at <= v.GunTo ? DarkTick : Tick;
            dc.DrawLine(pen, new Point(x, Top + Height), new Point(x, Top + Height - (i % 3 == 0 ? 11 : 6)));
        }
        Symbol(dc, Left - 15, Diamond, Hot);
        Symbol(dc, Left + Width + 15, Diamond, Hot);

        double? fill = v.FillFrom is { } from ? (Now - from) / v.BarMs : v.FillAt;
        if (fill == null && v.Number > 0 && v.Marks.Length > 0) fill = v.Marks[^1].At;
        if (fill is { } f)
            Symbol(dc, Left + Width * Math.Clamp(f, 0, 1), Pointer, v.FillFrom != null && v.FillResult == Result.TooLate ? Bad : Brushes.White);
    }

    private static void Symbol(DrawingContext dc, double x, Geometry shape, Brush color)
    {
        dc.PushTransform(new TranslateTransform(x, BarMiddle));
        dc.DrawGeometry(color, Outline, shape);
        dc.Pop();
    }

    private void Caption(DrawingContext dc, string text, double y, double size, Brush color)
    {
        // A dark outline keeps the letters legible over a bright shot without a backing panel.
        FormattedText words = Words(text, size, Bold, Brushes.Black);
        double x = Center - words.Width / 2, top = y - words.Height / 2;
        dc.DrawText(words, new Point(x - 1, top));
        dc.DrawText(words, new Point(x + 1, top));
        dc.DrawText(words, new Point(x, top - 1));
        dc.DrawText(words, new Point(x, top + 2));
        dc.DrawText(Words(text, size, Bold, color), new Point(x, top));
    }

    private void DrawMessage(DrawingContext dc, string text, string? title)
    {
        dc.DrawRectangle(Back, Edge, new Rect(1, 1, PanelWidth - 2, PanelHeight - 2));
        double top = 8;
        if (title != null)
        {
            FormattedText heading = Words(title, 20, Bold, Hot);
            dc.DrawText(heading, new Point(Center - heading.Width / 2, top));
            top += heading.Height + 3;
        }
        FormattedText body = Words(text, 15, Text, Ink);
        body.MaxTextWidth = PanelWidth - 30;
        body.TextAlignment = TextAlignment.Center;
        if (body.Height > PanelHeight - top - 6) body.SetFontSize(13);
        dc.DrawText(body, new Point(15, top + (PanelHeight - top - body.Height - 6) / 2));
    }

    private FormattedText Words(string text, double size, Typeface face, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, _scale);

    private static Geometry Shape(string path)
    {
        Geometry geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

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
