using System.IO;

namespace WindowOrganizer;

internal static class AppDataPaths
{
    private static readonly string RoamingDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WindowOrganizer");

    public static string LocalDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WindowOrganizer");

    public static string ProfilesPath => Path.Combine(LocalDirectory, "profiles.json");
    public static string SettingsPath => Path.Combine(LocalDirectory, "settings.json");

    public static void Initialize()
    {
        Directory.CreateDirectory(LocalDirectory);
        CopyLegacyFile("profiles.json");
        CopyLegacyFile("settings.json");
    }

    private static void CopyLegacyFile(string fileName)
    {
        var oldPath = Path.Combine(RoamingDirectory, fileName);
        var newPath = Path.Combine(LocalDirectory, fileName);
        if (!File.Exists(newPath) && File.Exists(oldPath))
            File.Copy(oldPath, newPath);
    }
}
