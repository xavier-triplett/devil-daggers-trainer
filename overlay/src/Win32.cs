using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DevilDaggersTrainer;

public static class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32")] public static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint window, out int process);

    public static bool IsForeground(int process) => GetWindowThreadProcessId(GetForegroundWindow(), out int owner) != 0 && owner == process;

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public Int32 X, Y; }
    [DllImport("user32")] private static extern Boolean GetClientRect(nint window, out Rect rect);
    [DllImport("user32")] private static extern Boolean ClientToScreen(nint window, ref Spot point);

    /// <summary>
    /// Finds the inside of a window on the screen, without its frame and title bar.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="area">Where its inside is, in screen pixels.</param>
    /// <returns>Whether the window could be measured.</returns>
    public static Boolean ClientArea(nint window, out Rect area)
    {
        area = default;
        Boolean measured = GetClientRect(window, out Rect inside);
        if (!measured)
        {
            return false;
        }
        Spot corner = new();
        Boolean placed = ClientToScreen(window, ref corner);
        if (!placed)
        {
            return false;
        }
        area = new Rect { Left = corner.X, Top = corner.Y, Right = corner.X + inside.Right, Bottom = corner.Y + inside.Bottom };
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Throttling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32")] private static extern bool SetProcessInformation(nint process, int kind, ref Throttling info, int size);
    [DllImport("kernel32")] private static extern nint GetCurrentProcess();

    // Windows slows timers down for programs in the background. This one needs them exact.
    public static void StayPunctual()
    {
        Throttling t = new() { Version = 1, ControlMask = 1 | 4, StateMask = 0 };
        SetProcessInformation(GetCurrentProcess(), 4, ref t, Marshal.SizeOf<Throttling>());
    }

    [DllImport("kernel32")] private static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32")] private static extern bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, bool resume);
    [DllImport("kernel32")] private static extern uint WaitForSingleObject(nint handle, uint ms);

    // Sleeps that can be shorter than a millisecond or so, without using up the processor.
    public sealed class Sleeper
    {
        private readonly nint _timer = CreateWaitableTimerExW(0, 0, 2, 0x1f0003);
        public void Wait(double ms)
        {
            long due = -(long)(ms * 10000);
            if (_timer == 0 || !SetWaitableTimer(_timer, in due, 0, 0, 0, false)) Thread.Sleep(Math.Max(1, (int)ms));
            else WaitForSingleObject(_timer, 1000);
        }
    }

    // Fills the screen with a windowed game, so overlays can always be seen. Undo puts it back.
    public sealed class Borderless
    {
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetStyle(nint window, int index);
        [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetStyle(nint window, int index, nint value);
        [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
        [DllImport("user32")] private static extern nint MonitorFromWindow(nint window, uint fallback);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

        private nint _window, _style;
        private Rect _rect;
        private const nint Caption = 0x00C00000, Frame = 0x00040000;
        private const uint NoOrder = 4, NoActivate = 0x10, FrameChanged = 0x20;

        public void Apply(nint window)
        {
            nint style = GetStyle(window, -16);
            if (window == 0 || (style & Caption) == 0) return; // already filling the screen
            MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetWindowRect(window, out Rect rect) || !GetMonitorInfoW(MonitorFromWindow(window, 2), ref info)) return;
            (_window, _style, _rect) = (window, style, rect);
            Rect m = info.Monitor;
            SetStyle(window, -16, style & ~(Caption | Frame));
            // One extra row keeps Windows from treating it as true fullscreen.
            SetWindowPos(window, 0, m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top + 1, NoOrder | NoActivate | FrameChanged);
        }

        public void Undo()
        {
            if (_window == 0) return;
            SetStyle(_window, -16, _style);
            SetWindowPos(_window, 0, _rect.Left, _rect.Top, _rect.Right - _rect.Left, _rect.Bottom - _rect.Top, NoOrder | NoActivate | FrameChanged);
            _window = 0;
        }
    }
}
