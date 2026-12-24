// Fonts, colors and text for the pictures above the game.
using System;
using System.IO;
using SkiaSharp;

namespace DevilDaggersTrainer;

/// <summary>
/// What the two overlay windows share. They draw on separate threads, so nothing here changes.
/// </summary>
public static class Hud
{
    public static readonly SKTypeface Pixel = SKTypeface.FromFile(Path.Combine(Places.Shipped, "art", "pit.ttf"));
    public static readonly SKTypeface Plain = SKTypeface.FromFamilyName("Helvetica Neue");
    public static readonly SKColor Silver = SKColor.Parse("#e1e2e4"), Gold = SKColor.Parse("#ffd26a"), Red = SKColor.Parse("#ff5d48"),
        Muted = SKColor.Parse("#b6b1ac"), Shadow = SKColor.Parse("#e0000000");

    /// <summary>
    /// A solid paint.
    /// </summary>
    /// <param name="color">Its color.</param>
    /// <returns>The paint.</returns>
    public static SKPaint Solid(SKColor color) => new() { Color = color, IsAntialias = true };

    /// <summary>
    /// A paint that goes from one color at the top of an area to another at the bottom.
    /// </summary>
    /// <param name="shade">The two colors.</param>
    /// <param name="top">The top of the area.</param>
    /// <param name="bottom">The bottom of the area.</param>
    /// <returns>The paint.</returns>
    public static SKPaint Shaded(Shade shade, Single top, Single bottom)
    {
        using SKShader shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom), [shade.Light, shade.Dark], SKShaderTileMode.Clamp);
        return new SKPaint { Shader = shader, IsAntialias = true };
    }
}

/// <summary>
/// Two colors to go from and to.
/// </summary>
public sealed record Shade(SKColor Light, SKColor Dark)
{
    /// <summary>
    /// Reads the colors.
    /// </summary>
    /// <param name="light">The top one.</param>
    /// <param name="dark">The bottom one.</param>
    /// <returns>The pair.</returns>
    public static Shade Of(String light, String dark) => new(SKColor.Parse(light), SKColor.Parse(dark));
}

/// <summary>
/// One line of text, measured.
/// </summary>
public sealed class Words : IDisposable
{
    private readonly String _text;
    private readonly SKPaint _paint;

    public Single Width { get; }
    public Single Height { get; }
    public Single Baseline { get; }

    /// <summary>
    /// Measures a line.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="face">Its font.</param>
    /// <param name="size">The font size.</param>
    public Words(String text, SKTypeface face, Double size)
    {
        _text = text;
        _paint = new SKPaint { Typeface = face, TextSize = (Single)size, IsAntialias = true, SubpixelText = true };
        SKFontMetrics metrics = _paint.FontMetrics;
        Baseline = -metrics.Ascent;
        Height = metrics.Descent - metrics.Ascent;
        Width = _paint.MeasureText(text);
    }

    /// <summary>
    /// Draws the line in one color.
    /// </summary>
    /// <param name="canvas">Where to draw.</param>
    /// <param name="x">Its left side.</param>
    /// <param name="top">Its top.</param>
    /// <param name="color">The color.</param>
    public void Draw(SKCanvas canvas, Double x, Double top, SKColor color)
    {
        _paint.Shader = null;
        _paint.Color = color;
        canvas.DrawText(_text, (Single)x, (Single)top + Baseline, _paint);
    }

    /// <summary>
    /// Draws the line shaded from top to bottom.
    /// </summary>
    /// <param name="canvas">Where to draw.</param>
    /// <param name="x">Its left side.</param>
    /// <param name="top">Its top.</param>
    /// <param name="shade">The colors.</param>
    public void Draw(SKCanvas canvas, Double x, Double top, Shade shade)
    {
        using SKPaint shaded = Hud.Shaded(shade, (Single)top, (Single)top + Height);
        _paint.Color = SKColors.Black;
        _paint.Shader = shaded.Shader;
        canvas.DrawText(_text, (Single)x, (Single)top + Baseline, _paint);
    }

    /// <inheritdoc />
    public void Dispose() => _paint.Dispose();
}
