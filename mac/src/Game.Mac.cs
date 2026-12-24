// How to reach the game's memory on a Mac, and where things are in the Mac build of the game.
// macOS asks for a password before one program may read another, and only for a program signed
// with the debugger entitlement in trainer.entitlements.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevilDaggersTrainer;

/// <summary>
/// macOS didn't let the trainer read the game. Asking again brings up its password window again.
/// </summary>
public sealed class NoAccessException(Int32 code) : InvalidOperationException($"macOS refused access to the game, code {code}");

public sealed partial record Layout
{
    /// <summary>
    /// Works out the places in a running game. They are the symbols verse2::globals and the vtable of
    /// TActual&lt;verse2::hero&gt;, which objects point 16 bytes into.
    /// </summary>
    /// <param name="moduleBase">Where the game's program is loaded.</param>
    /// <returns>The places.</returns>
    public static Layout For(nint moduleBase) => new(moduleBase + 0x202e78, moduleBase + 0x1f7750 + 0x10, Clock: 0x328, Alive: 0x32c);
}

public sealed unsafe partial class Game
{
    // One switch for the whole display and one for the gem counter, the keys Tab and 2. In this build they
    // are in the same object as the stats block.
    private const Int32 CST_DISPLAY_SWITCH = 0x7bc, CST_GEMS_SWITCH = 4;
    private const Int32 CST_READ = 1, CST_READ_WRITE = 3;
    private const Byte CST_COPY_ON_WRITE = 1, CST_PRIVATE = 2, CST_PRIVATE_ALIASED = 6;

    /// <summary>
    /// Asks macOS for access to the game.
    /// </summary>
    /// <param name="process">The game.</param>
    /// <returns>The port to read it through.</returns>
    private static nint Open(Process process)
    {
        Int32 result = task_for_pid(mach_task_self(), process.Id, out UInt32 task);
        if (result != 0)
        {
            Boolean gone = process.HasExited;
            throw gone ? new InvalidOperationException("The game closed") : new NoAccessException(result);
        }
        return (nint)task;
    }

    private void Close()
    {
        mach_port_deallocate(mach_task_self(), (UInt32)_handle);
    }

    /// <summary>
    /// Finds where the game's program is loaded, which is somewhere else every time.
    /// </summary>
    /// <returns>Where everything is.</returns>
    private Layout FindLayout()
    {
        const UInt32 CST_MACH_HEADER = 0xfeedfacf, CST_X64 = 0x01000007, CST_PROGRAM = 2;
        UInt32* header = stackalloc UInt32[4];
        foreach (Region region in Regions())
        {
            Boolean read = (region.Info.Protection & CST_READ) != 0 && Read(region.From, header, 4 * sizeof(UInt32));
            // Rosetta's own program is loaded too, but that one is for Apple's processors.
            if (read && header[0] == CST_MACH_HEADER && header[1] == CST_X64 && header[3] == CST_PROGRAM)
            {
                return Layout.For(region.From);
            }
        }
        throw new InvalidOperationException("The game is still starting");
    }

    private Boolean? CounterShown()
    {
        nint stats = 0;
        Byte[] switches = new Byte[CST_GEMS_SWITCH + 1];
        Boolean read = Read(_layout.Global, &stats, sizeof(nint)) && stats != 0 && Read(stats + CST_DISPLAY_SWITCH, switches);
        return read ? switches[0] != 0 && switches[CST_GEMS_SWITCH] != 0 : null;
    }

    /// <summary>
    /// Lists the ordinary writable memory, where the game keeps its objects. Untouched and shared memory is left out.
    /// </summary>
    /// <returns>The ranges, in order.</returns>
    private List<MemoryRange> Memory()
    {
        List<MemoryRange> all = [];
        foreach (Region region in Regions())
        {
            Boolean own = region.Info.ShareMode is CST_COPY_ON_WRITE or CST_PRIVATE or CST_PRIVATE_ALIASED;
            if (own && region.Info.Protection == CST_READ_WRITE)
            {
                all.Add(new MemoryRange(region.From, region.To));
            }
        }
        return all;
    }

    private sealed record Region(nint From, nint To, RegionInfo Info);

    private IEnumerable<Region> Regions()
    {
        UInt64 at = 0;
        UInt32 depth = 0;
        while (true)
        {
            UInt32 count = (UInt32)(Marshal.SizeOf<RegionInfo>() / sizeof(Int32));
            Int32 result = mach_vm_region_recurse((UInt32)_handle, ref at, out UInt64 size, ref depth, out RegionInfo info, ref count);
            if (result != 0)
            {
                yield break;
            }
            if (info.IsSubmap != 0)
            {
                depth++;
                continue;
            }
            yield return new Region((nint)at, (nint)(at + size), info);
            at += size;
        }
    }

    private bool Read(nint at, void* into, int size)
    {
        Int32 result = mach_vm_read_overwrite((UInt32)_handle, (UInt64)at, (UInt64)size, (UInt64)into, out UInt64 got);
        return result == 0 && got == (UInt64)size;
    }

    // vm_region_submap_info_64, which the system headers pack to 4 bytes.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct RegionInfo
    {
        public Int32 Protection, MaxProtection;
        public UInt32 Inheritance;
        public UInt64 Offset;
        public UInt32 Tag, Resident, SharedNowPrivate, SwappedOut, Dirtied, References;
        public UInt16 ShadowDepth;
        public Byte ExternalPager, ShareMode;
        public Int32 IsSubmap, Behavior;
        public UInt32 ObjectId;
        public UInt16 WiredCount, Padding;
        public UInt32 Reusable;
        public UInt64 FullObjectId;
    }

    private static UInt32 mach_task_self() => _self;
    private static readonly UInt32 _self = task_self_trap();

    private const String CST_SYSTEM = "/usr/lib/libSystem.dylib";
    [DllImport(CST_SYSTEM)] private static extern UInt32 task_self_trap();
    [DllImport(CST_SYSTEM)] private static extern Int32 task_for_pid(UInt32 self, Int32 process, out UInt32 task);
    [DllImport(CST_SYSTEM)] private static extern Int32 mach_port_deallocate(UInt32 self, UInt32 port);
    [DllImport(CST_SYSTEM)] private static extern Int32 mach_vm_read_overwrite(UInt32 task, UInt64 at, UInt64 size, UInt64 into, out UInt64 got);
    [DllImport(CST_SYSTEM)] private static extern Int32 mach_vm_region_recurse(UInt32 task, ref UInt64 at, out UInt64 size, ref UInt32 depth, out RegionInfo info, ref UInt32 count);
}
