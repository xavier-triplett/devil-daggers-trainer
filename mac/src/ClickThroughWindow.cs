// A see-through window above the game that shows a picture painted by hand. Clicks go through it and it
// never takes focus, so the game keeps every key and the mouse. It also shows above a game in full screen.
using System;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace DevilDaggersTrainer;

/// <summary>
/// The window and its picture. Everything but <see cref="Paint"/> is for the main thread only.
/// </summary>
public sealed class ClickThroughWindow : IDisposable
{
    private const String CST_GRAPHICS = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const String CST_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private static readonly nint Colors = CGColorSpaceCreateDeviceRGB();

    private readonly nint _window, _layer;
    private Area _area;

    public Boolean IsVisible { get; private set; }

    /// <summary>
    /// Makes the window, hidden.
    /// </summary>
    public ClickThroughWindow()
    {
        const Int32 CST_NON_ACTIVATING = 1 << 7, CST_BUFFERED = 2, CST_SCREEN_SAVER_LEVEL = 1000;
        const Int32 CST_ON_ALL_SPACES = 1 << 0, CST_STATIONARY = 1 << 4, CST_NOT_IN_CYCLE = 1 << 6, CST_OVER_FULL_SCREEN = 1 << 8;
        nint window = 0, layer = 0;
        Mac.Pooled(() =>
        {
            window = Mac.Send(Mac.Send(Mac.Class("NSPanel"), "alloc"), "initWithContentRect:styleMask:backing:defer:", new Area(0, 0, 10, 10), CST_NON_ACTIVATING, CST_BUFFERED, 0);
            Mac.Send(window, "setReleasedWhenClosed:", 0);
            Mac.Send(window, "setOpaque:", 0);
            Mac.Send(window, "setBackgroundColor:", Mac.Send(Mac.Class("NSColor"), "clearColor"));
            Mac.Send(window, "setHasShadow:", 0);
            Mac.Send(window, "setIgnoresMouseEvents:", 1);
            // A panel otherwise disappears whenever its own program isn't in front, which is always.
            Mac.Send(window, "setHidesOnDeactivate:", 0);
            Mac.Send(window, "setLevel:", CST_SCREEN_SAVER_LEVEL);
            Mac.Send(window, "setCollectionBehavior:", CST_ON_ALL_SPACES | CST_STATIONARY | CST_NOT_IN_CYCLE | CST_OVER_FULL_SCREEN);
            nint view = Mac.Send(window, "contentView");
            layer = Mac.Send(Mac.Send(Mac.Class("CALayer"), "layer"), "retain");
            // Setting the layer first makes it ours, and AppKit leaves its contents alone.
            Mac.Send(view, "setLayer:", layer);
            Mac.Send(view, "setWantsLayer:", 1);
        });
        (_window, _layer) = (window, layer);
    }

    /// <summary>
    /// Moves the window.
    /// </summary>
    /// <param name="area">Where to, in points from the top left of the main screen.</param>
    public void Place(Area area)
    {
        if (area == _area)
        {
            return;
        }
        _area = area;
        // Windows are placed from the bottom of the main screen up.
        Double bottom = Mac.Displays()[0].Area.Height - area.Bottom;
        Mac.Pooled(() => Mac.Send(_window, "setFrame:display:", area with { Top = bottom }, 0));
    }

    /// <summary>
    /// Shows the window without taking focus.
    /// </summary>
    public void Show()
    {
        if (!IsVisible)
        {
            Mac.Pooled(() => Mac.Send(_window, "orderFrontRegardless"));
            IsVisible = true;
        }
    }

    /// <summary>
    /// Hides the window.
    /// </summary>
    public void Hide()
    {
        if (IsVisible)
        {
            Mac.Pooled(() => Mac.Send(_window, "orderOut:", 0));
            IsVisible = false;
        }
    }

    /// <summary>
    /// Puts a picture in the window. Works from any thread.
    /// </summary>
    /// <param name="picture">The picture. It is copied, so it can be drawn on again right away.</param>
    public void Paint(SKBitmap picture)
    {
        const UInt32 CST_BGRA_PREMULTIPLIED = 2 | (2 << 12);
        nint data = CFDataCreate(allocator: 0, picture.GetPixels(), picture.ByteCount);
        nint source = CGDataProviderCreateWithCFData(data);
        nint image = CGImageCreate(picture.Width, picture.Height, 8, 32, picture.RowBytes, Colors, CST_BGRA_PREMULTIPLIED, source, decode: 0, smooth: 0, intent: 0);
        Mac.Pooled(() =>
        {
            nint transaction = Mac.Class("CATransaction");
            Mac.Send(transaction, "begin");
            // Otherwise macOS fades from one picture to the next.
            Mac.Send(transaction, "setDisableActions:", 1);
            Mac.Send(_layer, "setContents:", image);
            Mac.Send(transaction, "commit");
            Mac.Send(transaction, "flush");
        });
        CGImageRelease(image);
        Mac.CFRelease(source);
        Mac.CFRelease(data);
    }

    /// <summary>
    /// Lets go of the window.
    /// </summary>
    public void Dispose()
    {
        Hide();
        Mac.Pooled(() =>
        {
            Mac.Send(_window, "release");
            Mac.Send(_layer, "release");
        });
    }

    [DllImport(CST_GRAPHICS)] private static extern nint CGColorSpaceCreateDeviceRGB();
    [DllImport(CST_GRAPHICS)] private static extern nint CGDataProviderCreateWithCFData(nint data);
    [DllImport(CST_GRAPHICS)] private static extern nint CGImageCreate(nint width, nint height, nint bits, nint pixelBits, nint rowBytes, nint colors, UInt32 kind, nint source, nint decode, Byte smooth, Int32 intent);
    [DllImport(CST_GRAPHICS)] private static extern void CGImageRelease(nint image);
    [DllImport(CST_FOUNDATION)] private static extern nint CFDataCreate(nint allocator, nint bytes, nint length);
}

/// <summary>
/// Something to paint on, a number of pixels to every unit.
/// </summary>
public sealed class Picture : IDisposable
{
    private readonly SKCanvas _canvas;

    public SKBitmap Bitmap { get; }
    public Double Scale { get; }

    /// <summary>
    /// Makes room for a picture.
    /// </summary>
    /// <param name="width">Its width in units.</param>
    /// <param name="height">Its height in units.</param>
    /// <param name="scale">How many pixels one unit takes.</param>
    public Picture(Double width, Double height, Double scale)
    {
        Scale = scale;
        Bitmap = new SKBitmap(new SKImageInfo((Int32)Math.Ceiling(width * scale), (Int32)Math.Ceiling(height * scale), SKColorType.Bgra8888, SKAlphaType.Premul));
        _canvas = new SKCanvas(Bitmap);
    }

    /// <summary>
    /// Replaces the picture.
    /// </summary>
    /// <param name="draw">Draws it, in units.</param>
    public void Draw(Action<SKCanvas> draw)
    {
        _canvas.ResetMatrix();
        _canvas.Clear(SKColors.Transparent);
        _canvas.Scale((Single)Scale);
        draw(_canvas);
        _canvas.Flush();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _canvas.Dispose();
        Bitmap.Dispose();
    }
}
