// Switches for features that are built but not offered yet. Turning one off hides every way in, its code stays as it is.
namespace DevilDaggersTrainer;

/// <summary>
/// Which unfinished features the trainer shows.
/// </summary>
public static class Features
{
    /// <summary>
    /// The one minute aim drill with stationary targets.
    /// </summary>
    public static readonly bool CST_QUICK_AIM = false;

    /// <summary>
    /// The skull arena that compares look speeds over several rounds.
    /// </summary>
    public static readonly bool CST_SKULL_ARENA = false;
}
