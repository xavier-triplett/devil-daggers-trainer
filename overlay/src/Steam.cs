// Finds where Steam installed the game. It can be on any drive, and Steam keeps a list of its folders.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DevilDaggersTrainer;

/// <summary>
/// Looks through Steam's folders for Devil Daggers.
/// </summary>
public static class Steam
{
    private const String CST_GAME_IN_LIBRARY = @"steamapps\common\devildaggers", CST_GAME_PROGRAM = "dd.exe";

    /// <summary>
    /// Where Steam itself is, or null without Steam.
    /// </summary>
    public static String? Folder { get; set; } = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", defaultValue: null) as String;

    /// <summary>
    /// Whether the game is in a folder.
    /// </summary>
    /// <param name="folder">The folder to look in.</param>
    /// <returns>True when the game's program is there.</returns>
    public static Boolean HasGame(String folder)
    {
        return File.Exists(Path.Combine(folder, CST_GAME_PROGRAM));
    }

    /// <summary>
    /// Finds the game in any of Steam's folders.
    /// </summary>
    /// <returns>The game's folder, or null when it isn't installed.</returns>
    public static String? FindGame()
    {
        if (String.IsNullOrEmpty(Folder))
        {
            return null;
        }
        return Libraries(Folder).Select(library => Path.Combine(library, CST_GAME_IN_LIBRARY)).FirstOrDefault(HasGame);
    }

    /// <summary>
    /// Lists the folders Steam installs games in.
    /// </summary>
    /// <param name="steam">Where Steam itself is.</param>
    /// <returns>Steam's own folder first, then the ones the player added.</returns>
    private static List<String> Libraries(String steam)
    {
        List<String> libraries = [Path.GetFullPath(steam)];
        try
        {
            String list = File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
            foreach (Match match in Regex.Matches(list, "\"path\"\\s+\"([^\"]+)\""))
            {
                // Steam writes every backslash twice in this file.
                libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the list, Steam's own folder is still worth a look.
        }
        return libraries;
    }
}
