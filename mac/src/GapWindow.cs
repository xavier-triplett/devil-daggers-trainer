// How far you are ahead of your best run, drawn just right of the game's gem counter.
// overlay/src/GapWindow.cs explains how the game lays out that counter. The two draw the same thing.
using System;
using System.Globalization;
using SkiaSharp;

namespace DevilDaggersTrainer;

/// <summary>
/// The window with the gap to your best run in it.
/// </summary>
public sealed class GapWindow : IDisposable
{
    // The game's counter, in a window 480 units tall.
    private const Double CST_HUD_HEIGHT = 480, CST_DIGIT = 10, CST_AROUND_DIGITS = 19, CST_BEFORE_GEM = 2, CST_GEM_WIDTH = 15;
    private const Double CST_DIGITS_MIDDLE = 34.3;
    // Ours, in the same units.
    private const Double CST_WIDTH = 230, CST_HEIGHT = 46, CST_TOP = 20, CST_SPACE = 6, CST_GEMS_SIZE = 16, CST_HOMING_SIZE = 12, CST_BETWEEN = 8;

    private readonly ClickThroughWindow _window = new();
    private Picture? _picture;
    private Gap? _painted;

    /// <summary>
    /// Shows the gap next to the game's gem counter.
    /// </summary>
    /// <param name="gap">How far you are ahead.</param>
    /// <param name="inside">The inside of the game's window, on the screen.</param>
    /// <param name="counted">The number the game's counter shows, gems or homing, which decides how wide it is.</param>
    public void Show(Gap gap, Area inside, Int32 counted)
    {
        Double unit = inside.Height / CST_HUD_HEIGHT;
        if (unit <= 0)
        {
            Hide();
            return;
        }
        Double scale = unit * Mac.DisplayOf(inside).Scale;
        if (_picture == null || _picture.Scale != scale)
        {
            _picture?.Dispose();
            _picture = new Picture(CST_WIDTH, CST_HEIGHT, scale);
            _painted = null;
        }
        if (gap != _painted)
        {
            _picture.Draw(canvas => Draw(canvas, gap));
            _window.Paint(_picture.Bitmap);
            _painted = gap;
        }
        Int32 digits = Math.Max(0, counted).ToString(CultureInfo.InvariantCulture).Length;
        Double counter = (digits * CST_DIGIT + CST_AROUND_DIGITS) * unit;
        Double counterLeft = inside.Left + (inside.Width - counter) / 2;
        Double gemRight = counterLeft + (digits * CST_DIGIT + CST_BEFORE_GEM + CST_GEM_WIDTH) * unit;
        _window.Place(new Area(Math.Round(gemRight + CST_SPACE * unit), Math.Round(inside.Top + CST_TOP * unit), CST_WIDTH * unit, CST_HEIGHT * unit));
        _window.Show();
    }

    /// <summary>
    /// Hides the window until the next <see cref="Show"/>.
    /// </summary>
    public void Hide() => _window.Hide();

    /// <inheritdoc />
    public void Dispose()
    {
        _window.Dispose();
        _picture?.Dispose();
    }

    /// <summary>
    /// Draws the comparisons on the left, with farmed directly under lost on the right.
    /// </summary>
    public static void Draw(SKCanvas canvas, Gap gap)
    {
        const Double CST_LINE = 15;
        // Digits stand about seven tenths of the font size tall, so this puts their middle on the game's.
        Double size = gap.Gems == null ? CST_HOMING_SIZE : CST_GEMS_SIZE, x = 0;
        Double baseline = CST_DIGITS_MIDDLE - CST_TOP + size * .35;
        if (gap.Gems is { } gems)
        {
            x = Write(canvas, Signed(gems), CST_GEMS_SIZE, Tone(gems), 0, baseline);
            if (gap.HasHoming)
            {
                Double wide = Write(canvas, Signed(gap.Homing), CST_HOMING_SIZE, Tone(gap.Homing), 0, baseline + CST_LINE) + 4;
                wide += Write(canvas, "homing", CST_HOMING_SIZE, Hud.Muted, wide, baseline + CST_LINE);
                x = Math.Max(x, wide);
            }
            x += CST_BETWEEN;
        }

        if (gap.Lost is not { } lost)
        {
            return;
        }
        // Keep both counts in one column clear of the wider of the two comparisons.
        Double lostWidth = Write(canvas, lost.ToString(CultureInfo.InvariantCulture) + " lost", CST_HOMING_SIZE, lost > 0 ? Hud.Red : Hud.Muted, x, baseline);
        if (gap.Eaten > 0)
        {
            Write(canvas, gap.Eaten.ToString(CultureInfo.InvariantCulture) + " eaten", CST_HOMING_SIZE, Hud.Red, x + lostWidth + CST_BETWEEN, baseline);
        }
        if (gap.Farmed is { } farmed)
        {
            Write(canvas, farmed.ToString(CultureInfo.InvariantCulture) + " farmed", CST_HOMING_SIZE, farmed > 0 ? Hud.Gold : Hud.Muted, x, baseline + CST_LINE);
        }
    }

    /// <summary>
    /// Writes text with a dark copy just behind it, which keeps it readable over the arena.
    /// </summary>
    /// <param name="canvas">Where to draw.</param>
    /// <param name="text">The text.</param>
    /// <param name="size">The font size.</param>
    /// <param name="color">Its color.</param>
    /// <param name="x">Its left side.</param>
    /// <param name="baseline">The line it stands on.</param>
    /// <returns>How wide it is.</returns>
    private static Double Write(SKCanvas canvas, String text, Double size, SKColor color, Double x, Double baseline)
    {
        using Words words = new(text, Hud.Pixel, size);
        Double top = baseline - words.Baseline;
        words.Draw(canvas, x - .75, top, Hud.Shadow);
        words.Draw(canvas, x + 1, top + 1, Hud.Shadow);
        words.Draw(canvas, x, top, color);
        return words.Width;
    }

    private static String Signed(Int32 value)
    {
        if (value > 0)
        {
            return "+" + value.ToString(CultureInfo.InvariantCulture);
        }
        return value < 0 ? "\u2212" + (-value).ToString(CultureInfo.InvariantCulture) : "\u00b10";
    }

    private static SKColor Tone(Int32 value)
    {
        if (value > 0)
        {
            return Hud.Gold;
        }
        return value < 0 ? Hud.Red : Hud.Silver;
    }
}
