using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace WindowOrganizer;

internal static class ProfileCommandRunner
{
    public const string Usage =
        "Usage: windows-organizer.exe --profile <name>\n" +
        "       windows-organizer.exe <name>\n" +
        "       windows-organizer.exe --help";

    public static bool TryParse(string[] arguments, out string? profileName, out string error)
    {
        profileName = null;
        error = "";
        var args = arguments.ToList();
        if (args.Count == 1 && args[0] is "--help" or "-h" or "/?")
            return true;

        if (args.Count > 0 && args[0] is "apply" or "run")
            args.RemoveAt(0);

        var profileOptionIndex = args.FindIndex(argument =>
            argument.Equals("--profile", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("-profile", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("-p", StringComparison.OrdinalIgnoreCase));

        if (profileOptionIndex >= 0)
        {
            if (profileOptionIndex == args.Count - 1)
            {
                if (profileOptionIndex == 1 && !string.IsNullOrWhiteSpace(args[0]))
                {
                    profileName = args[0];
                    return true;
                }

                error = "The -profile option requires a profile name.";
                return false;
            }

            if (profileOptionIndex != args.Count - 2 || string.IsNullOrWhiteSpace(args[profileOptionIndex + 1]))
            {
                error = "Provide exactly one profile name.";
                return false;
            }

            profileName = args[profileOptionIndex + 1];
            return true;
        }

        if (args.Count == 1 && !args[0].StartsWith("-", StringComparison.Ordinal))
        {
            profileName = args[0];
            return true;
        }

        error = "A profile name is required.";
        return false;
    }

    public static ProfileCommandResult Apply(string profileName)
    {
        try
        {
            AppDataPaths.Initialize();
            if (!File.Exists(AppDataPaths.ProfilesPath))
            {
                var defaultProfiles = Path.Combine(AppContext.BaseDirectory, "default-profiles.json");
                if (File.Exists(defaultProfiles))
                    File.Copy(defaultProfiles, AppDataPaths.ProfilesPath);
            }

            if (!File.Exists(AppDataPaths.ProfilesPath))
                return new ProfileCommandResult(2, "No saved profiles were found.");

            var store = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(AppDataPaths.ProfilesPath));
            if (store?.Profiles is null)
                return new ProfileCommandResult(2, "The profile file is empty or invalid.");

            var profile = store.Profiles.FirstOrDefault(item =>
                string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                var available = string.Join(", ", store.Profiles.Select(item => item.Name));
                return new ProfileCommandResult(2, string.IsNullOrEmpty(available)
                    ? $"Profile '{profileName}' was not found; no profiles are saved."
                    : $"Profile '{profileName}' was not found. Available profiles: {available}");
            }

            if (profile.Windows is null || profile.Windows.Count == 0)
                return new ProfileCommandResult(2, $"Profile '{profile.Name}' has no windows to arrange.");

            var screens = Screen.AllScreens;
            if (screens.Length == 0)
                return new ProfileCommandResult(2, "No displays are available.");

            var screen = screens.FirstOrDefault(item =>
                             string.Equals(item.DeviceName, profile.DisplayDeviceName, StringComparison.OrdinalIgnoreCase))
                         ?? Screen.PrimaryScreen
                         ?? screens[0];
            var workArea = screen.WorkingArea;
            var usedWindows = new HashSet<IntPtr>();
            var runningWindows = WindowPositioner.GetOpenWindows();
            var results = new List<PlacementResult>();
            foreach (var slot in profile.Windows.Where(window => !window.IsFloating)
                         .Concat(profile.Windows.Where(window => window.IsFloating)
                             .OrderByDescending(window => Math.Clamp(window.Layer, 1, 4))))
            {
                if (!IsValidBounds(slot))
                    return new ProfileCommandResult(2, $"Profile '{profile.Name}' contains invalid window bounds.");

                var target = new System.Drawing.Rectangle(
                    workArea.Left + (int)Math.Round(workArea.Width * slot.Left),
                    workArea.Top + (int)Math.Round(workArea.Height * slot.Top),
                    (int)Math.Round(workArea.Width * slot.Width),
                    (int)Math.Round(workArea.Height * slot.Height));
                results.Add(WindowPositioner.Position(slot, target, usedWindows, runningWindows));
            }

            var failures = results.Where(result => !result.Success && !result.Skipped)
                .Select(result => result.Message)
                .ToList();
            var skipped = results.Count(result => result.Skipped);
            var placed = results.Count(result => result.Success && !result.Skipped);
            if (failures.Count > 0)
                return new ProfileCommandResult(4,
                    $"Applied {placed}; skipped {skipped}; {string.Join("  ", failures)}");
            if (placed == 0)
                return new ProfileCommandResult(3,
                    $"No apps in '{profile.Name}' are currently running. Nothing was moved.");

            return new ProfileCommandResult(0,
                $"Applied '{profile.Name}' to {placed} window(s); skipped {skipped} without an available open window.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ProfileCommandResult(2, $"Could not load or apply the profile: {exception.Message}");
        }
    }

    private static bool IsValidBounds(WindowSlot slot)
    {
        return double.IsFinite(slot.Left) && double.IsFinite(slot.Top) &&
               double.IsFinite(slot.Width) && double.IsFinite(slot.Height) &&
               slot.Left >= 0 && slot.Top >= 0 && slot.Width > 0 && slot.Height > 0 &&
               slot.Left + slot.Width <= 1.00001 && slot.Top + slot.Height <= 1.00001;
    }
}

internal sealed record ProfileCommandResult(int ExitCode, string Message);
