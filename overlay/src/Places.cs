// Where things are on Windows. The Mac version has its own.
using System;
using System.IO;
using Microsoft.Win32;

namespace DevilDaggersTrainer;

/// <summary>
/// The folders and names that differ from one system to the next.
/// </summary>
public static class Places
{
    public const String CST_GAME_PROCESS = "dd", CST_GAME_PROGRAM = "dd.exe", CST_GAME_IN_LIBRARY = @"steamapps\common\devildaggers";
    public const String CST_USUAL_GAME_FOLDER = @"C:\Program Files (x86)\Steam\steamapps\common\devildaggers";

    /// <summary>
    /// Where Steam itself is, or null without Steam.
    /// </summary>
    public static String? Steam => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", defaultValue: null) as String;

    /// <summary>
    /// Where the arenas that come with the trainer are.
    /// </summary>
    public static String Shipped => AppContext.BaseDirectory;

    /// <summary>
    /// Where the settings, the runs and the coach page are.
    /// </summary>
    public static String Data => AppContext.BaseDirectory;

    /// <summary>
    /// Where the game saves replays of normal runs.
    /// </summary>
    public static String GameSaves => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevilDaggers", "temp");
}
