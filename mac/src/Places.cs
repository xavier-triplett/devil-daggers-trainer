// Where things are on a Mac. The Windows version has its own.
using System;
using System.IO;

namespace DevilDaggersTrainer;

/// <summary>
/// The folders and names that differ from one system to the next.
/// </summary>
public static class Places
{
    // The game loads its files, and the arenas in mods, from inside its own app.
    public const String CST_GAME_PROCESS = "Devil Daggers", CST_GAME_PROGRAM = "../MacOS/Devil Daggers";
    public const String CST_GAME_IN_LIBRARY = "steamapps/common/devildaggers/Devil Daggers.app/Contents/Resources";
    public static readonly String CST_USUAL_GAME_FOLDER = Path.Combine(Support, "Steam", CST_GAME_IN_LIBRARY);

    private static String Support => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");

    /// <summary>
    /// Where Steam itself is.
    /// </summary>
    public static String? Steam => Path.Combine(Support, "Steam");

    /// <summary>
    /// Where the arenas, pages and artwork that come with the trainer are. In the app they have their own folder,
    /// because macOS only expects programs next to a program.
    /// </summary>
    public static String Shipped { get; } = FindShipped();

    private static String FindShipped()
    {
        String resources = Path.Combine(AppContext.BaseDirectory, "..", "Resources");
        return Directory.Exists(Path.Combine(resources, "arenas")) ? resources : AppContext.BaseDirectory;
    }

    /// <summary>
    /// Where the settings, the runs and the coach page are. Writing inside the app would break its signature,
    /// and with it the permission to read the game.
    /// </summary>
    public static String Data => Path.Combine(Support, "Devil Daggers Trainer");

    /// <summary>
    /// Where the game saves replays of normal runs.
    /// </summary>
    public static String GameSaves => Path.Combine(Support, "Devil Daggers", "temp");

    /// <summary>
    /// Puts the coach page and its artwork next to the runs it shows. A new version of the trainer replaces the old copies.
    /// </summary>
    public static void Prepare()
    {
        String art = Path.Combine(Data, "art");
        Directory.CreateDirectory(art);
        foreach (String page in new[] { "coach.html", "practice.html" })
        {
            File.Copy(Path.Combine(Shipped, page), Path.Combine(Data, page), overwrite: true);
        }
        foreach (String file in Directory.EnumerateFiles(Path.Combine(Shipped, "art")))
        {
            File.Copy(file, Path.Combine(art, Path.GetFileName(file)), overwrite: true);
        }
    }
}
