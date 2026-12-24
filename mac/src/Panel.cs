// Draws the shotgun bar, the homing gauge and the messages. It looks the same as the one on Windows,
// which draws with WPF, so a change here belongs in overlay/src/Panel.cs too.
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace DevilDaggersTrainer;

/// <summary>
/// What the coach has to say after a run.
/// </summary>
public sealed record Card(String Title, String Text);

/// <summary>
/// The panel under the crosshair. OverlayWindow uses BarMiddle to predict when the screen gets to the timing line.
/// </summary>
public sealed class Panel
{
    public const Double PanelWidth = 460, PanelHeight = 116, BarMiddle = 59, FlashMs = 600;
    private const Single CST_CENTER = (Single)PanelWidth / 2, CST_WIDTH = 324, CST_LEFT = CST_CENTER - CST_WIDTH / 2;
    private const Single CST_MIDDLE = (Single)BarMiddle, CST_TOP = CST_MIDDLE - 10, CST_HEIGHT = 20;

    private static readonly Shade Steel = Shade.Of("#f9f9fa", "#a2a8b3"), Track = Shade.Of("#17181c", "#3d3e42"),
        Window = Shade.Of("#a04e18", "#633313"), Ruby = Shade.Of("#ff7954", "#ab100c"),
        Gold = new(Hud.Gold, Hud.Gold), Red = new(Hud.Red, Hud.Red), Silver = new(Hud.Silver, Hud.Silver), White = new(SKColors.White, SKColors.White);
    private static readonly SKColor Back = SKColor.Parse("#ed000000"), Target = SKColor.Parse("#ffce3e"), Edge = SKColor.Parse("#88817b"),
        Tick = SKColor.Parse("#a6a3a0"), DarkTick = SKColor.Parse("#4f2909");

    public View? View;
    public String? Notice;
    public Card? Card;
    public Double Now;

    /// <summary>
    /// Draws the panel, in units before scaling.
    /// </summary>
    /// <param name="canvas">Where to draw.</param>
    public void Draw(SKCanvas canvas)
    {
        if (Notice != null || Card != null)
        {
            DrawMessage(canvas, Notice ?? Card!.Text, Notice == null ? Card?.Title : null);
            return;
        }
        if (View is not { } v)
        {
            return;
        }
        Boolean homing = v.Number > 0;
        String title = homing ? $"HOMING  ·  {v.Number}" : v.Word.ToUpperInvariant();
        Shade color = Steel;
        if (homing)
        {
            color = Now < v.NumberAt + FlashMs ? Gold : Steel;
        }
        else if (v.Result is Result.TooEarly or Result.TooLate or Result.TooSlow)
        {
            color = Red;
        }
        Caption(canvas, title, v.Hidden ? 42 : 21, size: 24, color);
        if (!v.Hidden)
        {
            DrawGauge(canvas, v);
        }
        // The next homing target may already differ from the number just released.
        String detail = v.Detail;
        if (homing)
        {
            detail = v.Result == Result.None ? v.Word : $"{v.Word}  ·  {detail}";
        }
        if (detail.Length == 0)
        {
            detail = $"Streak  {v.Streak}    ·    Best  {v.Best}";
        }
        Caption(canvas, detail, v.Hidden ? 72 : 94, size: 16, Silver);
    }

    private void DrawGauge(SKCanvas canvas, View v)
    {
        Fill(canvas, SKRect.Create(CST_LEFT - 2, CST_TOP - 2, CST_WIDTH + 4, CST_HEIGHT + 4), SKColors.Black);
        SKRect track = SKRect.Create(CST_LEFT - .5f, CST_TOP - .5f, CST_WIDTH + 1, CST_HEIGHT + 1);
        Fill(canvas, track, Track);
        using (SKPaint edge = Line(Edge, width: 1))
        {
            canvas.DrawRect(track, edge);
            // The darker band still fires a shotgun (or releases within one of the requested count).
            Fill(canvas, Band(v.GunFrom, v.GunTo), Window);
            Fill(canvas, Band(v.BandFrom, v.BandTo), Target);
            canvas.DrawLine(CST_LEFT, CST_TOP - 2, CST_LEFT + CST_WIDTH, CST_TOP - 2, edge);
        }
        using SKPaint tick = Line(Tick, width: 1), darkTick = Line(DarkTick, width: 1);
        Int32 ticks = (Int32)Math.Round(v.BarMs / Gun.TickMs);
        for (Int32 i = 1; i < ticks; i++)
        {
            Double at = (Double)i / ticks;
            Single x = CST_LEFT + CST_WIDTH * (Single)at;
            Boolean inWindow = at >= v.GunFrom && at <= v.GunTo;
            canvas.DrawLine(x, CST_TOP + CST_HEIGHT, x, CST_TOP + CST_HEIGHT - (i % 3 == 0 ? 11 : 6), inWindow ? darkTick : tick);
        }
        EndCap(canvas, CST_LEFT - 15);
        EndCap(canvas, CST_LEFT + CST_WIDTH + 15);

        Double? fill = v.FillFrom is { } from ? (Now - from) / v.BarMs : v.FillAt;
        if (fill == null && v.Number > 0 && v.Marks.Length > 0)
        {
            fill = v.Marks[^1].At;
        }
        if (fill is { } f)
        {
            Boolean late = v.FillFrom != null && v.FillResult == Result.TooLate;
            Symbol(canvas, CST_LEFT + CST_WIDTH * (Single)Math.Clamp(f, 0, 1), "M-7,-18 H7 L3,-12 2,10 0,17 -2,10 -3,-12 Z", late ? Red : White);
        }
    }

    private static SKRect Band(Double from, Double to) => SKRect.Create(CST_LEFT + CST_WIDTH * (Single)from, CST_TOP, CST_WIDTH * (Single)(to - from), CST_HEIGHT);

    private static void EndCap(SKCanvas canvas, Single x)
    {
        Symbol(canvas, x, "M-16,0 L-3,-3 0,-8 3,-3 16,0 3,3 0,8 -3,3 Z", Steel);
        Symbol(canvas, x, "M0,-8 L6,0 0,8 -6,0 Z", Ruby);
    }

    private static void Symbol(SKCanvas canvas, Single x, String shape, Shade shade)
    {
        using SKPath path = SKPath.ParseSvgPathData(shape);
        using SKPaint fill = Hud.Shaded(shade, path.Bounds.Top, path.Bounds.Bottom), outline = Line(SKColors.Black, width: 1.5f);
        canvas.Save();
        canvas.Translate(x, CST_MIDDLE);
        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, outline);
        canvas.Restore();
    }

    private static void Caption(SKCanvas canvas, String text, Double y, Double size, Shade shade)
    {
        // A dark outline keeps the letters legible over a bright shot without a backing panel.
        using Words words = new(text, Hud.Pixel, size);
        Double x = CST_CENTER - words.Width / 2, top = y - words.Height / 2;
        words.Draw(canvas, x - 1, top, SKColors.Black);
        words.Draw(canvas, x + 1, top, SKColors.Black);
        words.Draw(canvas, x, top - 1, SKColors.Black);
        words.Draw(canvas, x, top + 2, SKColors.Black);
        words.Draw(canvas, x, top, shade);
    }

    private static void DrawMessage(SKCanvas canvas, String text, String? title)
    {
        const Single CST_W = (Single)PanelWidth, CST_H = (Single)PanelHeight;
        Fill(canvas, SKRect.Create(0, 0, CST_W, CST_H), Back);
        using (SKPaint edge = Line(Edge, width: 1))
        {
            canvas.DrawLine(0, 1, CST_W, 1, edge);
            canvas.DrawLine(0, CST_H - 1, CST_W, CST_H - 1, edge);
        }
        Double top = 7;
        if (title != null)
        {
            top += DrawLines(canvas, Wrap(title.ToUpperInvariant(), Hud.Pixel, size: 16, CST_W - 28), Hud.Pixel, size: 16, top, Hud.Gold) + 4;
        }
        const Int32 CST_LARGEST = 15, CST_SMALLEST = 11;
        Double space = CST_H - top - 6;
        Int32 size = CST_LARGEST;
        List<String> lines = Wrap(text, Hud.Plain, size, CST_W - 32);
        while (size > CST_SMALLEST && HeightOf(lines, Hud.Plain, size) > space)
        {
            size--;
            lines = Wrap(text, Hud.Plain, size, CST_W - 32);
        }
        DrawLines(canvas, lines, Hud.Plain, size, top + (space - HeightOf(lines, Hud.Plain, size)) / 2, Hud.Silver);
    }

    /// <summary>
    /// Breaks text into lines that fit.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="face">Its font.</param>
    /// <param name="size">The font size.</param>
    /// <param name="width">The most a line can take.</param>
    /// <returns>The lines.</returns>
    private static List<String> Wrap(String text, SKTypeface face, Double size, Double width)
    {
        List<String> lines = [];
        String line = "";
        foreach (String word in text.Split(' '))
        {
            String longer = line == "" ? word : line + " " + word;
            using Words measured = new(longer, face, size);
            if (line != "" && measured.Width > width)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = longer;
            }
        }
        lines.Add(line);
        return lines;
    }

    private static Double HeightOf(List<String> lines, SKTypeface face, Double size)
    {
        using Words one = new("X", face, size);
        return one.Height * lines.Count;
    }

    private static Double DrawLines(SKCanvas canvas, List<String> lines, SKTypeface face, Double size, Double top, SKColor color)
    {
        Double at = top;
        foreach (String line in lines)
        {
            using Words words = new(line, face, size);
            words.Draw(canvas, CST_CENTER - words.Width / 2, at, color);
            at += words.Height;
        }
        return at - top;
    }

    private static void Fill(SKCanvas canvas, SKRect area, SKColor color)
    {
        using SKPaint paint = Hud.Solid(color);
        canvas.DrawRect(area, paint);
    }

    private static void Fill(SKCanvas canvas, SKRect area, Shade shade)
    {
        using SKPaint paint = Hud.Shaded(shade, area.Top, area.Bottom);
        canvas.DrawRect(area, paint);
    }

    private static SKPaint Line(SKColor color, Single width) => new() { Color = color, IsStroke = true, StrokeWidth = width, IsAntialias = true };
}
