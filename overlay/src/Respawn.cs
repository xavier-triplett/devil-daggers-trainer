// Brings a Squid back when one dies in the sensitivity test, so there are always six.
//
// The game works through its list of spawns one by one and looks at each only when its turn comes.
// The test's arena ends with a long row of empty ones, one a second. When a Squid dies, the next
// empty one becomes a Squid, and the game brings it in by itself.
//
//   list   squid squid squid squid squid squid  -  -  -  -  -  -  -  ...
//                                                  ^ now  ^ a Squid died, so this one becomes a Squid
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DevilDaggersTrainer;

/// <summary>
/// Keeps the number of Squids up in the running game.
/// </summary>
/// <remarks>Only ever writes to the list of the test's own arena, and only to the part that comes after its Squids.</remarks>
public sealed unsafe class Respawn : IDisposable
{
    public const Int32 CST_SQUIDS = 6;
    // Where things are in the arena object of Devil Daggers v3.2.
    private const Int32 CST_NEXT = 0x490, CST_LIST = 0x498, CST_LIST_END = 0x4a0;
    // One spawn in the list. The wait comes first and then the enemy.
    private const Int32 CST_SPAWN = 28, CST_ENEMY = 4;
    private const Int32 CST_SQUID = 1, CST_NOTHING = -1;
    private const Single CST_ROW_WAIT = 1, CST_LAST_WAIT = 36000;
    private const Int32 CST_FEWEST_SPAWNS = 100, CST_MOST_SPAWNS = 10000;
    private const Double CST_LOOK_AGAIN = 2000;

    private readonly Int32 _process;
    private readonly nint _arenaType;
    private readonly Func<List<nint>> _arenas;
    private nint _handle, _arena;
    private Double _nextSearch;
    private Boolean _missing, _stuck;

    public Action<String>? Log { get; set; }

    /// <summary>
    /// Follows the arena of one running game.
    /// </summary>
    /// <param name="process">The id of the game's process.</param>
    /// <param name="arenaType">What every arena object of the game starts with.</param>
    /// <param name="arenas">Searches the game's memory for everything that starts like an arena object.</param>
    public Respawn(Int32 process, nint arenaType, Func<List<nint>> arenas)
    {
        _process = process;
        _arenaType = arenaType;
        _arenas = arenas;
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
    /// Makes sure a new Squid is on its way for every one that died. Called several times a second.
    /// </summary>
    /// <param name="killed">How many Squids have died in this run.</param>
    public void Keep(Int32 killed)
    {
        Byte[]? list = Find(out Int32 next, out nint at);
        if (list == null)
        {
            if (!_missing)
            {
                Log?.Invoke("could not find the list of spawns, so a Squid that dies stays gone");
            }
            _missing = true;
            return;
        }
        _missing = false;

        // Going by how many are in the whole list needs no memory of what was done before. It also
        // clears out what an earlier run left behind, because a new run starts with no kills.
        Int32 spawns = list.Length / CST_SPAWN;
        Int32 want = CST_SQUIDS + killed;
        Int32 have = Enumerable.Range(0, spawns).Count(i => EnemyOf(list, i) == CST_SQUID);
        // The very next one could be read by the game at this moment, so it is left alone. So is the last one, which keeps the list from starting over.
        Int32 first = Math.Max(CST_SQUIDS, next + 1);
        Boolean wrote = true;
        for (Int32 i = first; i < spawns - 1 && have < want && wrote; i++)
        {
            if (EnemyOf(list, i) != CST_NOTHING)
            {
                continue;
            }
            wrote = Write(at + i * CST_SPAWN + CST_ENEMY, CST_SQUID);
            if (wrote)
            {
                have++;
                Log?.Invoke($"a Squid died, so another one comes in. {killed} killed in this run");
            }
        }
        for (Int32 i = spawns - 2; i >= first && have > want && wrote; i--)
        {
            if (EnemyOf(list, i) != CST_SQUID)
            {
                continue;
            }
            wrote = Write(at + i * CST_SPAWN + CST_ENEMY, CST_NOTHING);
            if (wrote)
            {
                have--;
            }
        }
        if (!wrote && !_stuck)
        {
            Log?.Invoke("could not change the list of spawns, so a Squid that dies stays gone");
        }
        _stuck = !wrote;
    }

    /// <summary>
    /// Reads the list of spawns of the arena in play.
    /// </summary>
    /// <param name="next">Which spawn comes next.</param>
    /// <param name="at">Where the list is.</param>
    /// <returns>The list, or null when the game isn't playing the test's arena.</returns>
    private Byte[]? Find(out Int32 next, out nint at)
    {
        next = 0;
        at = 0;
        // No arena type means a game this wasn't made for. Searching for it would match every empty word.
        if (_arenaType == 0)
        {
            return null;
        }
        if (_handle == 0)
        {
            _handle = OpenProcess(access: 0x0008 | 0x0010 | 0x0020 | 0x0400, inherit: false, _process);   // the usual reading, plus writing
        }
        if (_handle == 0)
        {
            return null;
        }
        // Checked every time, so a list that moved or belongs to another arena is never written to.
        Byte[]? list = null;
        if (_arena != 0)
        {
            list = ListOf(_arena, out next, out at);
        }
        if (list != null || Game.Now < _nextSearch)
        {
            return list;
        }

        Double began = Game.Now;
        List<nint> found = [];
        foreach (nint place in _arenas())
        {
            Byte[]? its = ListOf(place, out _, out _);
            if (its != null)
            {
                found.Add(place);
            }
        }
        _nextSearch = Game.Now + CST_LOOK_AGAIN;
        if (found.Count != 1)
        {
            _arena = 0;
            // The search comes back every two seconds, so this is said once and not every time.
            if (!_missing)
            {
                Log?.Invoke($"found {found.Count} arenas of the sensitivity test in {Game.Now - began:0} ms, so none of them is used");
            }
            return null;
        }
        _arena = found[0];
        Log?.Invoke($"found the list of spawns in {Game.Now - began:0} ms");
        return ListOf(_arena, out next, out at);
    }

    /// <summary>
    /// Reads the list of spawns of one arena object.
    /// </summary>
    /// <param name="arena">Where the object is.</param>
    /// <param name="next">Which spawn comes next.</param>
    /// <param name="at">Where the list is.</param>
    /// <returns>The list, or null when it isn't the one of the sensitivity test.</returns>
    private Byte[]? ListOf(nint arena, out Int32 next, out nint at)
    {
        next = 0;
        at = 0;
        Int64 type = 0, from = 0, to = 0;
        Int32 index = 0;
        Boolean read = Read(arena, &type, size: 8);
        read = read && Read(arena + CST_LIST, &from, size: 8);
        read = read && Read(arena + CST_LIST_END, &to, size: 8);
        read = read && Read(arena + CST_NEXT, &index, size: 4);
        Int64 length = to - from;
        if (!read || type != _arenaType || from == 0 || length % CST_SPAWN != 0 || length < CST_FEWEST_SPAWNS * CST_SPAWN || length > CST_MOST_SPAWNS * CST_SPAWN)
        {
            return null;
        }
        Byte[] list = new Byte[length];
        fixed (Byte* p = list)
        {
            read = Read((nint)from, p, list.Length);
        }
        if (!read || index < 0 || !IsTest(list))
        {
            return null;
        }
        next = index;
        at = (nint)from;
        return list;
    }

    /// <summary>
    /// Tells the list of the sensitivity test from any other.
    /// </summary>
    /// <param name="list">The list of spawns.</param>
    /// <returns>Whether it has the Squids, then the row and then the long wait at the end.</returns>
    private static Boolean IsTest(Byte[] list)
    {
        Int32 spawns = list.Length / CST_SPAWN;
        Boolean squids = Enumerable.Range(0, CST_SQUIDS).All(i => EnemyOf(list, i) == CST_SQUID);
        Boolean row = Enumerable.Range(CST_SQUIDS, spawns - CST_SQUIDS - 1).All(i => WaitOf(list, i) == CST_ROW_WAIT && (EnemyOf(list, i) == CST_NOTHING || EnemyOf(list, i) == CST_SQUID));
        return squids && row && WaitOf(list, spawns - 1) == CST_LAST_WAIT && EnemyOf(list, spawns - 1) == CST_NOTHING;
    }

    /// <summary>
    /// Reads which enemy one spawn brings in.
    /// </summary>
    /// <param name="list">The list of spawns.</param>
    /// <param name="spawn">Which one, counted from the first.</param>
    /// <returns>The game's number for the enemy.</returns>
    private static Int32 EnemyOf(Byte[] list, Int32 spawn) => BitConverter.ToInt32(list, spawn * CST_SPAWN + CST_ENEMY);

    /// <summary>
    /// Reads how long the game waits before one spawn.
    /// </summary>
    /// <param name="list">The list of spawns.</param>
    /// <param name="spawn">Which one, counted from the first.</param>
    /// <returns>The wait in seconds.</returns>
    private static Single WaitOf(Byte[] list, Int32 spawn) => BitConverter.ToSingle(list, spawn * CST_SPAWN);

    /// <summary>
    /// Sets which enemy one spawn of the running game brings in.
    /// </summary>
    /// <param name="at">Where the spawn keeps its enemy.</param>
    /// <param name="enemy">The game's number for the enemy.</param>
    /// <returns>Whether the game took it.</returns>
    private Boolean Write(nint at, Int32 enemy)
    {
        Boolean wrote = WriteProcessMemory(_handle, at, &enemy, size: 4, out nint got);
        return wrote && got == 4;
    }

    /// <summary>
    /// Reads from the running game.
    /// </summary>
    /// <param name="at">Where to read.</param>
    /// <param name="into">Where to put it.</param>
    /// <param name="size">How many bytes.</param>
    /// <returns>Whether all of it was read.</returns>
    private Boolean Read(nint at, void* into, Int32 size)
    {
        Boolean read = ReadProcessMemory(_handle, at, into, size, out nint got);
        return read && got == size;
    }

    [DllImport("kernel32")] private static extern nint OpenProcess(UInt32 access, Boolean inherit, Int32 id);
    [DllImport("kernel32")] private static extern Boolean CloseHandle(nint handle);
    [DllImport("kernel32")] private static extern Boolean ReadProcessMemory(nint handle, nint at, void* into, nint size, out nint got);
    [DllImport("kernel32")] private static extern Boolean WriteProcessMemory(nint handle, nint at, void* from, nint size, out nint wrote);
}
