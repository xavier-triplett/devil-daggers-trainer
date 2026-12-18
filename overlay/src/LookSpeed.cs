// Reads and sets the look speed of the running game, and of the settings file it starts from.
// Besides this the overlay only ever changes the spawns of its own sensitivity arena.
//
// The same block in the game's memory also holds a switch for each part of its display, one byte
// each, in the order of their keys after Tab's.
//
//   speed ... keys ... Tab  3  1  4  2
//                       |  |  |  |  └ gem counter
//                       |  |  |  └ a friend's time
//                       |  |  └ timer
//                       |  └ your best time
//                       └ the whole display
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace DevilDaggersTrainer;

/// <summary>
/// The look speed setting of the game.
/// </summary>
public sealed unsafe class LookSpeed : IDisposable
{
    // The settings file has the speed and then the keys. In memory the speed sits this far before the keys.
    private const Int32 CST_SPEED_IN_FILE = 0x0b, CST_KEYS_IN_FILE = 0x11, CST_KEYS_LENGTH = 32, CST_BEFORE_KEYS = 0xb0;
    // Measured in v3.2 by watching which bytes flipped with each press of Tab and 2.
    private const Int32 CST_DISPLAY_SWITCH = CST_BEFORE_KEYS + 0x218, CST_GEMS_SWITCH = 4;
    // Finding the block searches all of the game's memory, so after a failed search the display waits this long.
    private const Double CST_SEARCH_AGAIN_MS = 3000;
    private static readonly Byte[] CST_SIGNATURE = ":hx:cf:"u8.ToArray();

    private readonly Int32 _process;
    private readonly Func<List<MemoryRange>> _memory;
    private nint _handle, _at, _checkedAt;
    private Byte[] _keys = [];
    private Boolean _onStack;
    private Double _searchAgainAt;

    public static String ConfigFile { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevilDaggers", "config");
    public static Action<String>? Log { get; set; }

    /// <summary>
    /// Follows the look speed of one running game.
    /// </summary>
    /// <param name="process">The id of the game's process.</param>
    /// <param name="memory">Lists the memory the game keeps its objects in.</param>
    public LookSpeed(Int32 process, Func<List<MemoryRange>> memory)
    {
        _process = process;
        _memory = memory;
    }

    /// <summary>
    /// Lets go of the game.
    /// </summary>
    public void Dispose()
    {
        if (_handle != 0)
        {
            CloseHandle(_handle);
        }
        _handle = 0;
    }

    /// <summary>
    /// The speed the game will start with next time, or null when the file can't be read.
    /// </summary>
    public static Single? Saved
    {
        get
        {
            Byte[]? file = Config();
            return file == null ? null : BitConverter.ToSingle(file, CST_SPEED_IN_FILE);
        }
    }

    /// <summary>
    /// Changes the speed in the game's settings file and nothing else in it.
    /// </summary>
    /// <param name="speed">The speed to write.</param>
    /// <returns>Whether it worked.</returns>
    public static Boolean Save(Single speed)
    {
        Byte[]? file = Config();
        if (file == null)
        {
            return false;
        }
        BitConverter.GetBytes(speed).CopyTo(file, CST_SPEED_IN_FILE);
        try
        {
            File.WriteAllBytes(ConfigFile, file);
            Log?.Invoke("wrote the look speed to the game's settings file");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke("could not write the game's settings file. " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// Reads the game's settings file.
    /// </summary>
    /// <returns>The whole file, or null when it isn't there or isn't what it should be.</returns>
    private static Byte[]? Config()
    {
        try
        {
            Byte[] file = File.ReadAllBytes(ConfigFile);
            Boolean known = file.Length >= CST_KEYS_IN_FILE + CST_KEYS_LENGTH && file.AsSpan(0, CST_SIGNATURE.Length).SequenceEqual(CST_SIGNATURE);
            return known ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke("could not read the game's settings file. " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// The speed the game is using right now. Null when it can't be found, and then nothing is ever written.
    /// </summary>
    public Single? Now
    {
        get
        {
            Boolean found = Find();
            return found ? SpeedAt(_at) : null;
        }
        set
        {
            if (value == null || !Sane(value.Value))
            {
                return;
            }
            // Finding it checks that the place still holds the settings, so a stale address is never written to.
            Boolean found = Find();
            if (found)
            {
                Single speed = value.Value;
                WriteProcessMemory(_handle, _at, &speed, size: 4, out _);
            }
        }
    }

    /// <summary>
    /// Whether the game draws its gem counter right now. Tab hides the whole display and 2 hides just the counter.
    /// </summary>
    /// <returns>Null while the game's settings can't be found.</returns>
    public Boolean? GemCounterShown()
    {
        if (_at == 0 && Game.Now < _searchAgainAt)
        {
            return null;
        }
        Boolean found = Find();
        if (!found)
        {
            _searchAgainAt = Game.Now + CST_SEARCH_AGAIN_MS;
            return null;
        }
        // The switches only sit next to the block on the main thread's stack, not next to the copy a run makes.
        if (_checkedAt != _at)
        {
            _onStack = OnStack(_at);
            _checkedAt = _at;
        }
        if (!_onStack)
        {
            return null;
        }
        Byte[] switches = new Byte[CST_GEMS_SWITCH + 1];
        Boolean read = Read(_at + CST_DISPLAY_SWITCH, switches);
        if (!read)
        {
            return null;
        }
        return switches[0] != 0 && switches[CST_GEMS_SWITCH] != 0;
    }

    /// <summary>
    /// Looks up where the game keeps the speed, or checks that it is still where it was.
    /// </summary>
    /// <returns>Whether the place is known.</returns>
    private Boolean Find()
    {
        if (_handle == 0)
        {
            _handle = OpenProcess(access: 0x0008 | 0x0010 | 0x0020 | 0x0400, inherit: false, _process);   // the usual reading, plus writing
        }
        if (_handle == 0)
        {
            return false;
        }
        if (_at != 0)
        {
            Byte[] now = new Byte[CST_KEYS_LENGTH];
            Boolean read = Read(_at + CST_BEFORE_KEYS, now);
            if (read && now.AsSpan().SequenceEqual(_keys))
            {
                return true;
            }
        }

        _at = 0;
        Byte[]? file = Config();
        if (file == null)
        {
            return false;
        }
        _keys = file[CST_KEYS_IN_FILE..(CST_KEYS_IN_FILE + CST_KEYS_LENGTH)];
        List<nint> found = Places();
        // The real one is on the stack of the game's main thread. During a run there is also a copy
        // elsewhere, which the game overwrites from the real one every frame.
        if (found.Count > 1)
        {
            found = [.. found.Where(OnStack)];
        }
        if (found.Count > 1)
        {
            Single saved = BitConverter.ToSingle(file, CST_SPEED_IN_FILE);
            found = [.. found.Where(at => SpeedAt(at) == saved)];
        }
        if (found.Count != 1)
        {
            Log?.Invoke($"found {found.Count} places that could be the look speed, so none of them is used");
            return false;
        }
        _at = found[0];
        return true;
    }

    /// <summary>
    /// Searches the game's memory for its key settings.
    /// </summary>
    /// <returns>Every place where a sensible look speed sits in front of them.</returns>
    private List<nint> Places()
    {
        List<nint> found = [];
        Byte[] chunk = new Byte[1 << 22];
        foreach (MemoryRange range in _memory())
        {
            // Chunks overlap a little, so keys across the edge of one aren't missed.
            for (nint at = range.From; at < range.To; at += chunk.Length - CST_KEYS_LENGTH)
            {
                Int32 size = (Int32)Math.Min(chunk.Length, range.To - at);
                Boolean read = size >= CST_KEYS_LENGTH && Read(at, chunk.AsSpan(0, size));
                if (!read)
                {
                    break;
                }
                Int32 from = 0;
                Int32 hit = chunk.AsSpan(0, size).IndexOf(_keys);
                while (hit >= 0)
                {
                    nint place = at + from + hit - CST_BEFORE_KEYS;
                    Single? speed = SpeedAt(place);
                    if (speed != null && !found.Contains(place))
                    {
                        found.Add(place);
                    }
                    from += hit + 1;
                    hit = chunk.AsSpan(from, size - from).IndexOf(_keys);
                }
                if (size < chunk.Length)
                {
                    break;
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Tells a thread's stack from other memory. A stack grows down into a guard page, and nothing else has one below it.
    /// </summary>
    /// <param name="at">A place in the game's memory.</param>
    /// <returns>Whether it is on a stack.</returns>
    private Boolean OnStack(nint at)
    {
        nint known = Game.VirtualQueryEx(_handle, at, out Game.MemoryInfo info, sizeof(Game.MemoryInfo));
        nint from = info.AllocationBase;
        while (known != 0 && from < at)
        {
            known = Game.VirtualQueryEx(_handle, from, out info, sizeof(Game.MemoryInfo));
            if (known != 0 && (info.Protect & 0x100) != 0)
            {
                return true;
            }
            from = info.BaseAddress + info.RegionSize;
        }
        return false;
    }

    /// <summary>
    /// Reads a look speed.
    /// </summary>
    /// <param name="at">Where it is.</param>
    /// <returns>The speed, or null when what is there can't be one.</returns>
    private Single? SpeedAt(nint at)
    {
        Single speed = 0;
        Boolean read = Read(at, new Span<Byte>(&speed, 4));
        return read && Sane(speed) ? speed : null;
    }

    private static Boolean Sane(Single speed) => speed > .001f && speed < 10;

    private Boolean Read(nint at, Span<Byte> into)
    {
        fixed (Byte* p = into)
        {
            Boolean read = ReadProcessMemory(_handle, at, p, into.Length, out nint got);
            return read && got == into.Length;
        }
    }

    [DllImport("kernel32")] private static extern nint OpenProcess(UInt32 access, Boolean inherit, Int32 id);
    [DllImport("kernel32")] private static extern Boolean CloseHandle(nint handle);
    [DllImport("kernel32")] private static extern Boolean ReadProcessMemory(nint handle, nint at, void* into, nint size, out nint got);
    [DllImport("kernel32")] private static extern Boolean WriteProcessMemory(nint handle, nint at, void* from, nint size, out nint wrote);
}
