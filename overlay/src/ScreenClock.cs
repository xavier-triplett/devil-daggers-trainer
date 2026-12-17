using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DevilDaggersTrainer;

// Works out when a picture will really be visible.
//
//   painted --> Windows redraws all screens --> this screen refreshes --> the row lights up
//               on one shared clock             on its own clock          from the top down
public sealed class ScreenClock : IDisposable
{
    private sealed record Refresh(double At, double Every);

    private double _redrawEvery = 1000 / 60.0, _lastRedraw;
    private volatile Refresh? _refresh;
    private volatile string? _screen;
    private volatile bool _closing;

    // Time between redraws, in ms.
    public double RedrawEvery => _redrawEvery;

    public ScreenClock() => new Thread(FollowRefreshes) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();

    public void Dispose() => _closing = true;

    // The screen the window is on, by its Windows device name.
    public void Follow(string screen) => _screen = screen;

    // Returns just after Windows has redrawn the screens.
    public void WaitForRedraw()
    {
        if (DwmFlush() != 0) Thread.Sleep(10);
        double now = Game.Now, passed = now - _lastRedraw;
        _lastRedraw = now;
        double every = passed / Math.Max(1, Math.Round(passed / _redrawEvery));
        if (every is > 2 and < 50) _redrawEvery += .02 * (every - _redrawEvery);
    }

    // When the next redraw lights up a row. Down is how far down the screen the row is, 0 to 1.
    public double NextVisible(double down)
    {
        // By the time Windows reports a redraw as done, the picture has been handed to the screen.
        double redrawn = _lastRedraw + _redrawEvery;
        Refresh? refresh = _refresh;
        if (refresh == null) return redrawn + (.5 + down) * _redrawEvery;
        double shown = refresh.At + Math.Ceiling((redrawn - refresh.At) / refresh.Every) * refresh.Every;
        return shown + down * refresh.Every;
    }

    // Looks at the screen's own refresh a few times a second. In between it is steady enough to predict.
    private void FollowRefreshes()
    {
        while (!_closing)
        {
            string? screen = _screen;
            Adapter adapter = new() { Screen = screen ?? "" };
            if (screen == null || D3DKMTOpenAdapterFromGdiDisplayName(ref adapter) != 0)
            {
                _refresh = null;
                Thread.Sleep(500);
                continue;
            }
            Source source = new() { Adapter = adapter.Handle, Id = adapter.Source };
            Refresh? known = FirstRefresh(ref source);
            while (!_closing && known != null && _screen == screen)
            {
                _refresh = known;
                Thread.Sleep(200);
                known = LaterRefresh(ref source, known);
            }
            if (known == null) Thread.Sleep(500);
            _refresh = null;
            D3DKMTCloseAdapter(ref adapter.Handle);
        }
    }

    // The time between refreshes has to be right from the start. Counting the refreshes in
    // a longer gap depends on it, and a wrong count would look right forever after.
    // One late wake-up must not decide it, so this takes the middle of several.
    private static Refresh? FirstRefresh(ref Source source)
    {
        double[] gaps = new double[15];
        if (D3DKMTWaitForVerticalBlankEvent(ref source) != 0) return null;
        double last = Game.Now;
        for (int i = 0; i < gaps.Length; i++)
        {
            if (D3DKMTWaitForVerticalBlankEvent(ref source) != 0) return null;
            double now = Game.Now;
            gaps[i] = now - last;
            last = now;
        }
        Array.Sort(gaps);
        return new Refresh(last, gaps[gaps.Length / 2]);
    }

    // Null if the time passed is not a whole number of refreshes, so it gets measured again.
    private static Refresh? LaterRefresh(ref Source source, Refresh before)
    {
        if (D3DKMTWaitForVerticalBlankEvent(ref source) != 0) return null;
        double now = Game.Now, count = (now - before.At) / before.Every, whole = Math.Max(1, Math.Round(count));
        return Math.Abs(count - whole) > .25 ? null : new Refresh(now, (now - before.At) / whole);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Adapter
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Screen;
        public uint Handle, IdLow, IdHigh, Source;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Source { public uint Adapter, Device, Id; }

    [DllImport("dwmapi")] private static extern int DwmFlush();
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern int D3DKMTOpenAdapterFromGdiDisplayName(ref Adapter adapter);
    [DllImport("gdi32")] private static extern int D3DKMTWaitForVerticalBlankEvent(ref Source source);
    [DllImport("gdi32")] private static extern int D3DKMTCloseAdapter(ref uint adapter);
}
