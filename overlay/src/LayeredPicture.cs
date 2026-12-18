// A picture painted by hand into a see-through window above the game. Clicks go through the
// window and it never takes focus, so the game keeps every key and the mouse.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace DevilDaggersTrainer;

/// <summary>
/// The painted picture, in the form Windows wants for a see-through window.
/// </summary>
public sealed class LayeredPicture : IDisposable
{
    private readonly Int32 _width, _height;
    private readonly RenderTargetBitmap _bitmap;
    private readonly DrawingVisual _visual = new();
    private readonly nint _dc, _section, _pixels, _before;

    public Double Scale { get; }

    /// <summary>
    /// Makes room for a picture.
    /// </summary>
    /// <param name="width">Its width before scaling.</param>
    /// <param name="height">Its height before scaling.</param>
    /// <param name="scale">How many screen pixels one unit takes.</param>
    public LayeredPicture(Double width, Double height, Double scale)
    {
        Scale = scale;
        _width = (Int32)Math.Ceiling(width * scale);
        _height = (Int32)Math.Ceiling(height * scale);
        _bitmap = new RenderTargetBitmap(_width, _height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        BitmapInfo info = new() { Size = 40, Width = _width, Height = -_height, Planes = 1, BitCount = 32 };
        _dc = CreateCompatibleDC(0);
        _section = CreateDIBSection(_dc, in info, usage: 0, out _pixels, file: 0, offset: 0);
        _before = SelectObject(_dc, _section);
    }

    /// <summary>
    /// The settings for a window that shows such a picture.
    /// </summary>
    /// <param name="caption">The window's name, which only tools that list windows show.</param>
    /// <returns>What to create the window with.</returns>
    public static Forms.CreateParams ClickThrough(String caption)
    {
        const Int32 CST_POPUP = unchecked((Int32)0x80000000);
        const Int32 CST_TOPMOST = 8, CST_TRANSPARENT = 0x20, CST_TOOL_WINDOW = 0x80, CST_LAYERED = 0x80000, CST_NO_ACTIVATE = 0x08000000;
        return new Forms.CreateParams { Caption = caption, Style = CST_POPUP, ExStyle = CST_TOPMOST | CST_TRANSPARENT | CST_TOOL_WINDOW | CST_LAYERED | CST_NO_ACTIVATE };
    }

    /// <summary>
    /// Paints the picture and puts it in the window.
    /// </summary>
    /// <param name="window">A window made with <see cref="ClickThrough"/>.</param>
    /// <param name="draw">Draws the picture, in units before scaling.</param>
    public void Show(nint window, Action<DrawingContext> draw)
    {
        using (DrawingContext dc = _visual.RenderOpen())
        {
            draw(dc);
        }
        _bitmap.Clear();
        _bitmap.Render(_visual);
        _bitmap.CopyPixels(new Int32Rect(0, 0, _width, _height), _pixels, _width * _height * 4, _width * 4);
        Size size = new() { Width = _width, Height = _height };
        Point from = default;
        Blend blend = new() { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(window, screen: 0, to: 0, in size, _dc, in from, key: 0, in blend, flags: 2);
    }

    /// <summary>
    /// Lets go of the picture's memory.
    /// </summary>
    public void Dispose()
    {
        SelectObject(_dc, _before);
        DeleteObject(_section);
        DeleteDC(_dc);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size { public Int32 Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public Int32 X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Blend { public Byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public Int32 Size, Width, Height;
        public Int16 Planes, BitCount;
        public Int32 Compression, ImageSize, XPerMeter, YPerMeter, Used, Important, Colors;
    }

    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo info, UInt32 usage, out nint pixels, nint file, UInt32 offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32")] private static extern Boolean DeleteObject(nint item);
    [DllImport("gdi32")] private static extern Boolean DeleteDC(nint dc);
    [DllImport("user32")] private static extern Boolean UpdateLayeredWindow(nint window, nint screen, nint to, in Size size, nint dc, in Point from, UInt32 key, in Blend blend, UInt32 flags);
}
