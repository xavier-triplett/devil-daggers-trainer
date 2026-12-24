// How far you are ahead of your best run, drawn just right of the game's gem counter. Clicks go
// through it and it never takes focus.
//
// The game centers its counter under the timer, and everything in it grows with the window's height.
// In a window 480 pixels tall its font is one screen pixel per pixel of the font:
//
//      ┌ each digit takes 10 ┐┌ 2 ┐┌─ gem 15 ─┐
//      [ 1 ][ 2 ][ 3 ]       ..   [   ◆    ]   +12      <- ours, 6 to the right
//      └──────── centered as if 19 wider than the digits ────────┘
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace DevilDaggersTrainer;

/// <summary>
/// The window with the gap to your best run in it.
/// </summary>
public sealed class GapWindow : Forms.NativeWindow, IDisposable
{
    // The game's counter, measured from pictures of it at 1120 by 480 and 1920 by 1081.
    private const Double CST_HUD_HEIGHT = 480, CST_DIGIT = 10, CST_AROUND_DIGITS = 19, CST_BEFORE_GEM = 2, CST_GEM_WIDTH = 15;
    private const Double CST_DIGITS_MIDDLE = 34.3;
    // Ours, in the same units.
    private const Double CST_WIDTH = 230, CST_HEIGHT = 46, CST_TOP = 20, CST_SPACE = 6, CST_GEMS_SIZE = 16, CST_HOMING_SIZE = 12, CST_BETWEEN = 8;

    private LayeredPicture? _picture;
    private Gap? _painted;
    private Boolean _shown;
    private Int32 _x, _y;

    /// <summary>
    /// Makes the window, hidden.
    /// </summary>
    public GapWindow()
    {
        CreateHandle(LayeredPicture.ClickThrough("Devil Daggers Trainer gems against your best"));
    }

    /// <summary>
    /// Shows the gap next to the game's gem counter.
    /// </summary>
    /// <param name="gap">How far you are ahead.</param>
    /// <param name="client">The inside of the game's window, on the screen.</param>
    /// <param name="counted">The number the game's counter shows, gems or homing, which decides how wide it is.</param>
    public void Show(Gap gap, Win32.Rect client, Int32 counted)
    {
        Double unit = (client.Bottom - client.Top) / CST_HUD_HEIGHT;
        if (unit <= 0)
        {
            Hide();
            return;
        }
        if (_picture == null || _picture.Scale != unit)
        {
            _picture?.Dispose();
            _picture = new LayeredPicture(CST_WIDTH, CST_HEIGHT, unit);
            _painted = null;
        }
        if (gap != _painted)
        {
            _picture.Show(Handle, dc => Draw(dc, gap, unit));
            _painted = gap;
        }

        Int32 digits = Math.Max(0, counted).ToString(CultureInfo.InvariantCulture).Length;
        Double counter = (digits * CST_DIGIT + CST_AROUND_DIGITS) * unit;
        Double counterLeft = client.Left + (client.Right - client.Left - counter) / 2;
        Double gemRight = counterLeft + (digits * CST_DIGIT + CST_BEFORE_GEM + CST_GEM_WIDTH) * unit;
        Int32 x = (Int32)Math.Round(gemRight + CST_SPACE * unit), y = (Int32)Math.Round(client.Top + CST_TOP * unit);
        if (!_shown || x != _x || y != _y)
        {
            const UInt32 CST_NO_SIZE = 1, CST_NO_ACTIVATE = 0x10, CST_NO_OWNER_ORDER = 0x200;
            SetWindowPos(Handle, after: -1, x, y, width: 0, height: 0, CST_NO_SIZE | CST_NO_ACTIVATE | CST_NO_OWNER_ORDER);
            (_x, _y) = (x, y);
        }
        if (!_shown)
        {
            const Int32 CST_SHOW_WITHOUT_FOCUS = 4;
            ShowWindow(Handle, CST_SHOW_WITHOUT_FOCUS);
            _shown = true;
        }
    }

    /// <summary>
    /// Hides the window until the next <see cref="Show"/>.
    /// </summary>
    public void Hide()
    {
        if (!_shown)
        {
            return;
        }
        ShowWindow(Handle, how: 0);
        _shown = false;
    }

    /// <summary>
    /// Lets go of the window.
    /// </summary>
    public void Dispose()
    {
        _picture?.Dispose();
        DestroyHandle();
    }

    /// <summary>
    /// Draws the gems and the gems lost on the counter's line, and the homing under them once either run has its level 3 hand.
    /// The gems eaten by spiders follow the ones lost, once there are any.
    /// Without a run to compare with it draws just the gems lost and eaten.
    /// </summary>
    /// <param name="dc">Where to draw, in the counter's units.</param>
    /// <param name="gap">How far you are ahead.</param>
    /// <param name="unit">Screen pixels to a unit, for sharp text.</param>
    private static void Draw(DrawingContext dc, Gap gap, Double unit)
    {
        String lostText = gap.Lost.ToString(CultureInfo.InvariantCulture) + " lost";
        Brush lostTone = gap.Lost > 0 ? Hud.Red : Hud.Muted;
        FormattedText lost = Words(lostText, CST_HOMING_SIZE, lostTone, unit);
        FormattedText lostShadow = Words(lostText, CST_HOMING_SIZE, Hud.Shadow, unit);
        if (gap.Gems == null)
        {
            // On its own it takes the place of the gap, level with the middle of the game's digits.
            Double lostTop = CST_DIGITS_MIDDLE - CST_TOP - (lost.Baseline - CST_HOMING_SIZE * .35);
            Shadowed(dc, lost, lostShadow, new Point(0, lostTop));
            DrawEaten(dc, gap.Eaten, new Point(lost.WidthIncludingTrailingWhitespace + CST_BETWEEN, lostTop), unit);
            return;
        }
        String gemsText = Signed(gap.Gems.Value);
        FormattedText gems = Words(gemsText, CST_GEMS_SIZE, Tone(gap.Gems.Value), unit);
        // Digits stand about seven tenths of the font size tall, so this puts their middle on the game's.
        Double gemsTop = CST_DIGITS_MIDDLE - CST_TOP - (gems.Baseline - CST_GEMS_SIZE * .35);
        Shadowed(dc, gems, Words(gemsText, CST_GEMS_SIZE, Hud.Shadow, unit), new Point(0, gemsTop));
        // The gems lost so far share the line, on the same baseline as the gap.
        Point lostAt = new(gems.WidthIncludingTrailingWhitespace + CST_BETWEEN, gemsTop + gems.Baseline - lost.Baseline);
        Shadowed(dc, lost, lostShadow, lostAt);
        DrawEaten(dc, gap.Eaten, new Point(lostAt.X + lost.WidthIncludingTrailingWhitespace + CST_BETWEEN, lostAt.Y), unit);
        if (!gap.HasHoming)
        {
            return;
        }
        String homingText = Signed(gap.Homing);
        FormattedText homing = Words(homingText, CST_HOMING_SIZE, Tone(gap.Homing), unit);
        FormattedText word = Words("homing", CST_HOMING_SIZE, Hud.Muted, unit);
        Double homingTop = gemsTop + gems.Height - 2;
        Shadowed(dc, homing, Words(homingText, CST_HOMING_SIZE, Hud.Shadow, unit), new Point(0, homingTop));
        Point wordAt = new(homing.WidthIncludingTrailingWhitespace + 4, homingTop + homing.Baseline - word.Baseline);
        Shadowed(dc, word, Words("homing", CST_HOMING_SIZE, Hud.Shadow, unit), wordAt);
    }

    /// <summary>
    /// Draws the gems eaten by spiders, or nothing while there are none.
    /// </summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="eaten">How many there are.</param>
    /// <param name="at">The top left corner of the text.</param>
    /// <param name="unit">Screen pixels to a unit, for sharp text.</param>
    private static void DrawEaten(DrawingContext dc, Int32 eaten, Point at, Double unit)
    {
        if (eaten <= 0)
        {
            return;
        }
        String text = eaten.ToString(CultureInfo.InvariantCulture) + " eaten";
        Shadowed(dc, Words(text, CST_HOMING_SIZE, Hud.Red, unit), Words(text, CST_HOMING_SIZE, Hud.Shadow, unit), at);
    }

    /// <summary>
    /// Draws text with a dark copy just behind it, which keeps it readable over the arena.
    /// </summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="text">The text.</param>
    /// <param name="shadow">The same text in the shadow's color.</param>
    /// <param name="at">Its top left corner.</param>
    private static void Shadowed(DrawingContext dc, FormattedText text, FormattedText shadow, Point at)
    {
        dc.DrawText(shadow, new Point(at.X - .75, at.Y));
        dc.DrawText(shadow, new Point(at.X + 1, at.Y + 1));
        dc.DrawText(text, at);
    }

    private static String Signed(Int32 value)
    {
        if (value > 0)
        {
            return "+" + value.ToString(CultureInfo.InvariantCulture);
        }
        if (value < 0)
        {
            return "\u2212" + (-value).ToString(CultureInfo.InvariantCulture);
        }
        return "\u00b10";
    }

    private static Brush Tone(Int32 value)
    {
        if (value > 0)
        {
            return Hud.Gold;
        }
        return value < 0 ? Hud.Red : Hud.Silver;
    }

    private static FormattedText Words(String text, Double size, Brush brush, Double unit)
    {
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Hud.Pixel, size, brush, unit);
    }

    [DllImport("user32")] private static extern Boolean ShowWindow(nint window, Int32 how);
    [DllImport("user32")] private static extern Boolean SetWindowPos(nint window, nint after, Int32 x, Int32 y, Int32 width, Int32 height, UInt32 flags);
}
