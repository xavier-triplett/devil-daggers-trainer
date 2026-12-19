using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static DevilDaggersTrainer.Hud;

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

    private static readonly Brush Steel = Shaded("#f9f9fa", "#a2a8b3"), Back = Solid("#ed000000"),
        Track = Shaded("#17181c", "#3d3e42"), Window = Shaded("#a04e18", "#633313"), Target = Solid("#ffce3e"),
        Ruby = Shaded("#ff7954", "#ab100c");
    private static readonly Pen Outline = Line("#000000", 1.5), Edge = Line("#88817b", 1),
        Tick = Line("#a6a3a0", 1), DarkTick = Line("#4f2909", 1);
    private static readonly Typeface Text = new("Segoe UI");
    private static readonly Geometry Gem = Shape("M0,-8 L6,0 0,8 -6,0 Z");
    private static readonly Geometry Tip = Shape("M-16,0 L-3,-3 0,-8 3,-3 16,0 3,3 0,8 -3,3 Z");
    private static readonly Geometry Pointer = Shape("M-7,-18 H7 L3,-12 2,10 0,17 -2,10 -3,-12 Z");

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
        Brush color = homing ? (Now < v.NumberAt + FlashMs ? Gold : Steel)
            : v.Result is Result.TooEarly or Result.TooLate or Result.TooSlow ? Red : Steel;
        Caption(dc, title, v.Hidden ? 42 : 21, 24, color);

        if (!v.Hidden) DrawGauge(dc, v);

        // The next homing target may already differ from the number just released.
        string detail = v.Detail;
        if (homing) detail = v.Result == Result.None ? v.Word : $"{v.Word}  ·  {detail}";
        if (detail.Length == 0) detail = $"Streak  {v.Streak}    ·    Best  {v.Best}";
        Caption(dc, detail, v.Hidden ? 72 : 94, 16, Silver);
    }

    private void DrawGauge(DrawingContext dc, View v)
    {
        dc.DrawRectangle(Brushes.Black, null, new Rect(Left - 2, Top - 2, Width + 4, Height + 4));
        dc.DrawRectangle(Track, Edge, new Rect(Left - .5, Top - .5, Width + 1, Height + 1));
        // The darker band still fires a shotgun (or releases within one of the requested count).
        dc.DrawRectangle(Window, null, new Rect(Left + Width * v.GunFrom, Top, Width * (v.GunTo - v.GunFrom), Height));
        dc.DrawRectangle(Target, null, new Rect(Left + Width * v.BandFrom, Top, Width * (v.BandTo - v.BandFrom), Height));
        dc.DrawLine(Edge, new Point(Left, Top - 2), new Point(Left + Width, Top - 2));
        int ticks = (int)Math.Round(v.BarMs / Gun.TickMs);
        for (int i = 1; i < ticks; i++)
        {
            double at = (double)i / ticks, x = Left + Width * at;
            Pen pen = at >= v.GunFrom && at <= v.GunTo ? DarkTick : Tick;
            dc.DrawLine(pen, new Point(x, Top + Height), new Point(x, Top + Height - (i % 3 == 0 ? 11 : 6)));
        }
        EndCap(dc, Left - 15);
        EndCap(dc, Left + Width + 15);

        double? fill = v.FillFrom is { } from ? (Now - from) / v.BarMs : v.FillAt;
        if (fill == null && v.Number > 0 && v.Marks.Length > 0) fill = v.Marks[^1].At;
        if (fill is { } f)
            Symbol(dc, Left + Width * Math.Clamp(f, 0, 1), Pointer, v.FillFrom != null && v.FillResult == Result.TooLate ? Red : Brushes.White);
    }

    private static void EndCap(DrawingContext dc, double x)
    {
        Symbol(dc, x, Tip, Steel);
        Symbol(dc, x, Gem, Ruby);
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
        FormattedText words = Words(text, size, Pixel, Brushes.Black);
        double x = Center - words.Width / 2, top = y - words.Height / 2;
        dc.DrawText(words, new Point(x - 1, top));
        dc.DrawText(words, new Point(x + 1, top));
        dc.DrawText(words, new Point(x, top - 1));
        dc.DrawText(words, new Point(x, top + 2));
        dc.DrawText(Words(text, size, Pixel, color), new Point(x, top));
    }

    private void DrawMessage(DrawingContext dc, string text, string? title)
    {
        dc.DrawRectangle(Back, null, new Rect(0, 0, PanelWidth, PanelHeight));
        dc.DrawLine(Edge, new Point(0, 1), new Point(PanelWidth, 1));
        dc.DrawLine(Edge, new Point(0, PanelHeight - 1), new Point(PanelWidth, PanelHeight - 1));
        double top = 7;
        if (title != null)
        {
            FormattedText heading = Words(title.ToUpperInvariant(), 16, Pixel, Gold);
            heading.MaxTextWidth = PanelWidth - 28;
            heading.TextAlignment = TextAlignment.Center;
            dc.DrawText(heading, new Point(14, top));
            top += heading.Height + 4;
        }
        FormattedText body = Words(text, 15, Text, Silver);
        body.MaxTextWidth = PanelWidth - 32;
        body.TextAlignment = TextAlignment.Center;
        double space = PanelHeight - top - 6;
        for (int size = 14; size >= 11 && body.Height > space; size--) body.SetFontSize(size);
        dc.DrawText(body, new Point(16, top + (space - body.Height) / 2));
    }

    private FormattedText Words(string text, double size, Typeface face, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, _scale);

    private static Geometry Shape(string path)
    {
        Geometry geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private static Pen Line(string color, double width)
    {
        Pen pen = new(Solid(color), width);
        pen.Freeze();
        return pen;
    }
}
