// How to reach the game's memory on Windows, and where things are in dd.exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevilDaggersTrainer;

public sealed partial record Layout
{
    public static Layout For(nint moduleBase) => new(moduleBase + 0x256dc0, moduleBase + 0x1fdb18, Clock: 0x350, Alive: 0x354);
}

public sealed unsafe partial class Game
{
    private LookSpeed? _look;

    private static nint Open(Process process)
    {
        nint handle = OpenProcess(0x0010 | 0x0400, false, process.Id); // read memory, query
        return handle != 0 ? handle : throw new InvalidOperationException("Could not open the game");
    }

    // A game that is still starting may not have its main module yet.
    private Layout FindLayout() => Layout.For(Process.MainModule?.BaseAddress ?? throw new InvalidOperationException("The game is still starting"));

    private void Close()
    {
        _look?.Dispose();
        CloseHandle(_handle);
    }

    private Boolean? CounterShown()
    {
        _look ??= new LookSpeed(Process.Id, Memory);
        return _look.GemCounterShown();
    }

    // Ordinary writable memory, where the game keeps its objects.
    private List<MemoryRange> Memory()
    {
        List<MemoryRange> all = [];
        nint at = 0;
        while (VirtualQueryEx(_handle, at, out MemoryInfo info, sizeof(MemoryInfo)) != 0)
        {
            nint end = info.BaseAddress + info.RegionSize;
            if (info.State == 0x1000 && info.Type == 0x20000 && info.Protect == 0x04) all.Add(new MemoryRange(info.BaseAddress, end));
            if (end <= at) break;
            at = end;
        }
        return all;
    }

    private bool Read(nint at, void* into, int size) => ReadProcessMemory(_handle, at, into, size, out nint got) && got == size;

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryInfo
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect, PartitionId;
        public nint RegionSize;
        public uint State, Protect, Type, Padding;
    }

    [DllImport("kernel32")] private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32")] private static extern bool ReadProcessMemory(nint handle, nint at, void* into, nint size, out nint got);
    [DllImport("kernel32")] internal static extern nint VirtualQueryEx(nint handle, nint at, out MemoryInfo info, nint size);
}
