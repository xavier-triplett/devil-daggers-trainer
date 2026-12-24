// The parts of macOS the trainer talks to directly: exact sleeping, whose window is where,
// and just enough Objective-C to put a picture above another program.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DevilDaggersTrainer;

/// <summary>
/// A rectangle in points, from the top left of the main screen.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public record struct Area(Double Left, Double Top, Double Width, Double Height)
{
    public readonly Double Right => Left + Width;
    public readonly Double Bottom => Top + Height;
}

/// <summary>
/// A screen, and how many pixels it has to a point.
/// </summary>
public sealed record Display(UInt32 Id, Area Area, Double Scale);

/// <summary>
/// Calls into macOS.
/// </summary>
public static unsafe class Mac
{
    private const String CST_SYSTEM = "/usr/lib/libSystem.dylib", CST_OBJC = "/usr/lib/libobjc.dylib";
    private const String CST_GRAPHICS = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const String CST_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const Int32 CST_NUMBER_INT = 9;

    // Asking for a class of a library that isn't loaded gives nothing, and sending messages to nothing does nothing.
    static Mac()
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
    }

    [DllImport(CST_OBJC)] private static extern nint objc_getClass(String name);
    [DllImport(CST_OBJC)] private static extern nint sel_registerName(String name);
    [DllImport(CST_OBJC)] private static extern nint objc_autoreleasePoolPush();
    [DllImport(CST_OBJC)] private static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send0(nint to, nint what);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send1(nint to, nint what, nint a);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send2(nint to, nint what, UInt64 a, nint b);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern void SendDouble(nint to, nint what, Double a);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern void SendArea(nint to, nint what, Area a);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern void SendArea1(nint to, nint what, Area a, nint b);
    [DllImport(CST_OBJC, EntryPoint = "objc_msgSend")] private static extern nint SendArea3(nint to, nint what, Area a, nint b, nint c, nint d);

    public static nint Class(String name) => objc_getClass(name);
    public static nint Send(nint to, String what) => Send0(to, sel_registerName(what));
    public static nint Send(nint to, String what, nint a) => Send1(to, sel_registerName(what), a);
    public static void Send(nint to, String what, Double a) => SendDouble(to, sel_registerName(what), a);
    public static void Send(nint to, String what, Area a) => SendArea(to, sel_registerName(what), a);
    public static void Send(nint to, String what, Area a, nint b) => SendArea1(to, sel_registerName(what), a, b);
    public static nint Send(nint to, String what, Area a, nint b, nint c, nint d) => SendArea3(to, sel_registerName(what), a, b, c, d);

    /// <summary>
    /// Does something with a pool for the objects macOS makes along the way. Without one they pile up on a thread of our own.
    /// </summary>
    /// <param name="work">What to do.</param>
    public static void Pooled(Action work)
    {
        nint pool = objc_autoreleasePoolPush();
        try
        {
            work();
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    /// <summary>
    /// The program that has the keyboard.
    /// </summary>
    /// <returns>Its process id, or 0.</returns>
    public static Int32 InFront()
    {
        Int32 id = 0;
        Pooled(() =>
        {
            nint program = Send(Send(Class("NSWorkspace"), "sharedWorkspace"), "frontmostApplication");
            id = program == 0 ? 0 : (Int32)Send(program, "processIdentifier");
        });
        return id;
    }

    /// <summary>
    /// Keeps macOS from slowing down this program's timers while it is in the background. This one needs them exact.
    /// </summary>
    public static void StayPunctual()
    {
        const UInt64 CST_USER_INITIATED_BUT_MAY_SLEEP = 0x00ffffff & ~(1UL << 20), CST_LATENCY_CRITICAL = 0xff00000000;
        Pooled(() =>
        {
            nint reason = Marshal.StringToCoTaskMemUTF8("Following the game's ticks");
            nint text = Send(Class("NSString"), "stringWithUTF8String:", reason);
            nint activity = Send2(Send(Class("NSProcessInfo"), "processInfo"), sel_registerName("beginActivityWithOptions:reason:"),
                CST_USER_INITIATED_BUT_MAY_SLEEP | CST_LATENCY_CRITICAL, text);
            // It lasts as long as the object does.
            Send(activity, "retain");
            Marshal.FreeCoTaskMem(reason);
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct Timebase { public UInt32 Numerator, Denominator; }
    [DllImport(CST_SYSTEM)] private static extern Int32 mach_timebase_info(out Timebase info);
    [DllImport(CST_SYSTEM)] private static extern UInt64 mach_absolute_time();
    [DllImport(CST_SYSTEM)] private static extern Int32 mach_wait_until(UInt64 at);
    [DllImport(CST_SYSTEM)] private static extern Int32 pthread_set_qos_class_self_np(UInt32 kind, Int32 lower);
    private static readonly Double _ticksPerMs = TicksPerMs();

    private static Double TicksPerMs()
    {
        mach_timebase_info(out Timebase info);
        return 1e6 * info.Denominator / info.Numerator;
    }

    /// <summary>
    /// Sleeps, also for less than a millisecond, without using up the processor.
    /// </summary>
    /// <param name="ms">How long.</param>
    public static void Wait(Double ms)
    {
        if (ms > 0)
        {
            mach_wait_until(mach_absolute_time() + (UInt64)(ms * _ticksPerMs));
        }
    }

    /// <summary>
    /// Turns a time on macOS' own clock into one on the trainer's.
    /// </summary>
    /// <param name="ticks">The time in mach ticks.</param>
    /// <returns>The time in ms, as <see cref="Game.Now"/> gives it.</returns>
    public static Double ToNow(UInt64 ticks) => Game.Now + ((Double)ticks - mach_absolute_time()) / _ticksPerMs;

    /// <summary>
    /// Puts the calling thread among the ones macOS runs first.
    /// </summary>
    public static void RunFirst()
    {
        const UInt32 CST_USER_INTERACTIVE = 0x21;
        pthread_set_qos_class_self_np(CST_USER_INTERACTIVE, lower: 0);
    }

    [DllImport(CST_GRAPHICS)] private static extern Int32 CGGetActiveDisplayList(UInt32 most, UInt32* displays, out UInt32 count);
    [DllImport(CST_GRAPHICS)] private static extern Area CGDisplayBounds(UInt32 display);
    [DllImport(CST_GRAPHICS)] private static extern nint CGDisplayCopyDisplayMode(UInt32 display);
    [DllImport(CST_GRAPHICS)] private static extern nint CGDisplayModeGetPixelWidth(nint mode);
    [DllImport(CST_GRAPHICS)] private static extern nint CGDisplayModeGetWidth(nint mode);
    [DllImport(CST_GRAPHICS)] private static extern void CGDisplayModeRelease(nint mode);
    [DllImport(CST_GRAPHICS)] private static extern nint CGWindowListCopyWindowInfo(UInt32 which, UInt32 relativeTo);
    [DllImport(CST_GRAPHICS)] private static extern Byte CGRectMakeWithDictionaryRepresentation(nint dictionary, out Area area);
    [DllImport(CST_FOUNDATION)] private static extern nint CFArrayGetCount(nint array);
    [DllImport(CST_FOUNDATION)] private static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CST_FOUNDATION)] private static extern nint CFDictionaryGetValue(nint dictionary, nint key);
    [DllImport(CST_FOUNDATION)] private static extern Byte CFNumberGetValue(nint number, nint type, out Int32 value);
    [DllImport(CST_FOUNDATION)] public static extern void CFRelease(nint item);

    private static readonly nint _graphics = NativeLibrary.Load(CST_GRAPHICS);
    private static readonly nint _ownerKey = Key("kCGWindowOwnerPID"), _layerKey = Key("kCGWindowLayer"), _boundsKey = Key("kCGWindowBounds");

    private static nint Key(String name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(_graphics, name));

    /// <summary>
    /// The screens, the main one first.
    /// </summary>
    /// <returns>At least one screen.</returns>
    public static List<Display> Displays()
    {
        const Int32 CST_MOST = 16;
        UInt32* ids = stackalloc UInt32[CST_MOST];
        CGGetActiveDisplayList(CST_MOST, ids, out UInt32 count);
        List<Display> all = [];
        for (Int32 i = 0; i < count; i++)
        {
            nint mode = CGDisplayCopyDisplayMode(ids[i]);
            Double scale = 1;
            if (mode != 0)
            {
                scale = (Double)CGDisplayModeGetPixelWidth(mode) / CGDisplayModeGetWidth(mode);
                CGDisplayModeRelease(mode);
            }
            all.Add(new Display(ids[i], CGDisplayBounds(ids[i]), scale));
        }
        return all;
    }

    /// <summary>
    /// The screen that has the middle of an area on it.
    /// </summary>
    /// <param name="area">The area.</param>
    /// <returns>The screen, or the main one when the area is on none of them.</returns>
    public static Display DisplayOf(Area area)
    {
        List<Display> all = Displays();
        Double x = area.Left + area.Width / 2, y = area.Top + area.Height / 2;
        return all.Find(d => x >= d.Area.Left && x < d.Area.Right && y >= d.Area.Top && y < d.Area.Bottom) ?? all[0];
    }

    /// <summary>
    /// Finds the inside of a program's biggest window, without its title bar.
    /// </summary>
    /// <param name="process">The program.</param>
    /// <returns>Where it is, or null while none is on a screen.</returns>
    public static Area? WindowOf(Int32 process)
    {
        const UInt32 CST_ON_SCREEN = 1;
        const Int32 CST_MENU_BAR = 24;
        const Double CST_TITLE_BAR = 28, CST_SMALLEST = 100;
        nint list = CGWindowListCopyWindowInfo(CST_ON_SCREEN, relativeTo: 0);
        if (list == 0)
        {
            return null;
        }
        Area? biggest = null;
        List<Area> menuBars = [];
        for (nint i = 0; i < CFArrayGetCount(list); i++)
        {
            nint window = CFArrayGetValueAtIndex(list, i);
            CFNumberGetValue(CFDictionaryGetValue(window, _ownerKey), CST_NUMBER_INT, out Int32 owner);
            CFNumberGetValue(CFDictionaryGetValue(window, _layerKey), CST_NUMBER_INT, out Int32 layer);
            Boolean measured = CGRectMakeWithDictionaryRepresentation(CFDictionaryGetValue(window, _boundsKey), out Area area) != 0;
            if (!measured)
            {
                continue;
            }
            if (layer == CST_MENU_BAR)
            {
                menuBars.Add(area);
            }
            Boolean candidate = owner == process && area.Width >= CST_SMALLEST && area.Height >= CST_SMALLEST;
            if (candidate && (biggest == null || area.Width * area.Height > biggest.Value.Width * biggest.Value.Height))
            {
                biggest = area;
            }
        }
        CFRelease(list);
        if (biggest is not { } found)
        {
            return null;
        }
        Area screen = DisplayOf(found).Area;
        // Next to a notch a game in full screen starts below the top of the screen, just like a window under the menu bar.
        // Only the window has the menu bar with it.
        Boolean menuBar = menuBars.Exists(bar => bar.Left == screen.Left && bar.Top == screen.Top && bar.Width == screen.Width);
        Boolean fills = found.Width >= screen.Width && found.Bottom >= screen.Bottom && (found.Top <= screen.Top || !menuBar);
        return fills ? found : found with { Top = found.Top + CST_TITLE_BAR, Height = found.Height - CST_TITLE_BAR };
    }
}
