// Works out when a picture will really be visible.
//
//   painted --> macOS puts all windows together --> the screen shows it, from the top down
//               for this screen's next refresh
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DevilDaggersTrainer;

/// <summary>
/// Follows the refreshes of one screen.
/// </summary>
public sealed unsafe class ScreenClock : IDisposable
{
    private const String CST_VIDEO = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";

    private readonly AutoResetEvent _refreshed = new(false);
    private readonly GCHandle _self;
    private readonly Lock _lock = new();
    private UInt32 _screen;
    private nint _link;
    private Boolean _closed;
    private Double _next, _every = 1000 / 60.0;

    /// <summary>
    /// Starts without a screen.
    /// </summary>
    public ScreenClock()
    {
        _self = GCHandle.Alloc(this);
    }

    /// <summary>
    /// Changes which screen to follow.
    /// </summary>
    /// <param name="screen">The screen.</param>
    public void Follow(UInt32 screen)
    {
        lock (_lock)
        {
            if (_closed || (screen == _screen && _link != 0))
            {
                return;
            }
            Stop();
            _screen = screen;
            Int32 made = CVDisplayLinkCreateWithCGDisplay(screen, out _link);
            if (made != 0)
            {
                _link = 0;
                return;
            }
            CVDisplayLinkSetOutputCallback(_link, &Refreshed, GCHandle.ToIntPtr(_self));
            CVDisplayLinkStart(_link);
        }
    }

    /// <summary>
    /// Stops following until the next <see cref="Follow"/>, so a hidden overlay costs nothing.
    /// </summary>
    public void Rest()
    {
        lock (_lock)
        {
            Stop();
        }
    }

    // Stopping waits for a callback that is running, and the callback never takes the lock.
    private void Stop()
    {
        if (_link == 0)
        {
            return;
        }
        CVDisplayLinkStop(_link);
        CVDisplayLinkRelease(_link);
        _link = 0;
    }

    /// <summary>
    /// Stops for good.
    /// </summary>
    public void Dispose()
    {
        lock (_lock)
        {
            Stop();
            _closed = true;
        }
        _self.Free();
    }

    /// <summary>
    /// Returns just after the screen has refreshed.
    /// </summary>
    public void WaitForRefresh()
    {
        const Int32 CST_NO_SCREEN_MS = 50;
        _refreshed.WaitOne(CST_NO_SCREEN_MS);
    }

    /// <summary>
    /// When a picture painted now lights up a row.
    /// </summary>
    /// <param name="down">How far down the screen the row is, 0 to 1.</param>
    /// <returns>The time, as <see cref="Game.Now"/> gives it.</returns>
    public Double NextVisible(Double down) => Volatile.Read(ref _next) + down * Volatile.Read(ref _every);

    [UnmanagedCallersOnly]
    private static Int32 Refreshed(nint link, TimeStamp* now, TimeStamp* output, UInt64 flags, UInt64* flagsOut, nint context)
    {
        ScreenClock clock = (ScreenClock)GCHandle.FromIntPtr(context).Target!;
        if (output->VideoTimeScale > 0 && output->VideoRefreshPeriod > 0)
        {
            Volatile.Write(ref clock._every, 1000.0 * output->VideoRefreshPeriod / output->VideoTimeScale);
        }
        Volatile.Write(ref clock._next, Mac.ToNow(output->HostTime));
        clock._refreshed.Set();
        return 0;
    }

    // CVTimeStamp
    [StructLayout(LayoutKind.Sequential)]
    private struct TimeStamp
    {
        public UInt32 Version;
        public Int32 VideoTimeScale;
        public Int64 VideoTime;
        public UInt64 HostTime;
        public Double RateScalar;
        public Int64 VideoRefreshPeriod;
        public fixed Byte Smpte[24];
        public UInt64 Flags, Reserved;
    }

    [DllImport(CST_VIDEO)] private static extern Int32 CVDisplayLinkCreateWithCGDisplay(UInt32 display, out nint link);
    [DllImport(CST_VIDEO)] private static extern Int32 CVDisplayLinkSetOutputCallback(nint link, delegate* unmanaged<nint, TimeStamp*, TimeStamp*, UInt64, UInt64*, nint, Int32> callback, nint context);
    [DllImport(CST_VIDEO)] private static extern Int32 CVDisplayLinkStart(nint link);
    [DllImport(CST_VIDEO)] private static extern Int32 CVDisplayLinkStop(nint link);
    [DllImport(CST_VIDEO)] private static extern void CVDisplayLinkRelease(nint link);
}
