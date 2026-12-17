using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WindowOrganizer;

internal static class AppCatalog
{
    public static IReadOnlyList<AppChoice> GetInstalledApps()
    {
        var choices = new List<AppChoice>();
        AddStartMenuShortcuts(choices);
        AddAppsFolderEntries(choices);
        AddUninstallEntries(choices);
        return choices
            .OrderBy(choice => choice.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void AddStartMenuShortcuts(List<AppChoice> choices)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
            return;

        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            if (shell is null)
                return;

            dynamic scriptShell = shell;
            foreach (var root in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
                     }.Where(Directory.Exists))
            {
                foreach (var shortcutPath in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    object? shortcut = null;
                    try
                    {
                        shortcut = scriptShell.CreateShortcut(shortcutPath);
                        dynamic link = shortcut;
                        var targetPath = (string?)link.TargetPath;
                        if (string.IsNullOrWhiteSpace(targetPath) ||
                            !string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var displayName = Path.GetFileNameWithoutExtension(shortcutPath);
                        AddOrMerge(choices, new AppChoice(
                            displayName,
                            Path.GetFileNameWithoutExtension(targetPath),
                            Path.GetFullPath(targetPath),
                            "",
                            ""));
                    }
                    catch (COMException)
                    {
                        // Ignore a shortcut that cannot be read; the AppsFolder pass can still expose it.
                    }
                    catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
                    {
                        // Ignore a shortcut with an invalid target path.
                    }
                    finally
                    {
                        ReleaseComObject(shortcut);
                    }
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // The AppsFolder pass remains available when a Start Menu folder cannot be read.
        }
        catch (IOException)
        {
            // The AppsFolder pass remains available when a Start Menu folder cannot be read.
        }
        finally
        {
            ReleaseComObject(shell);
        }
    }

    private static void AddAppsFolderEntries(List<AppChoice> choices)
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application")
                        ?? throw new InvalidOperationException("Windows Explorer's app catalog is unavailable.");
        object? shell = null;
        object? folder = null;
        object? items = null;
        try
        {
            shell = Activator.CreateInstance(shellType)
                    ?? throw new InvalidOperationException("Windows Explorer's app catalog could not be opened.");
            dynamic shellApplication = shell;
            folder = shellApplication.NameSpace("shell:AppsFolder");
            if (folder is null)
                throw new InvalidOperationException("Windows Explorer's installed-app list could not be opened.");

            dynamic appFolder = folder;
            items = appFolder.Items();
            if (items is null)
                throw new InvalidOperationException("Windows Explorer returned no installed-app list.");

            dynamic appItems = items;
            var count = (int)appItems.Count;
            for (var index = 0; index < count; index++)
            {
                object? item = null;
                try
                {
                    item = appItems.Item(index);
                    if (item is null)
                        continue;

                    dynamic app = item;
                    var displayName = ((string?)app.Name)?.Trim();
                    var applicationId = ((string?)app.Path)?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(applicationId))
                        continue;

                    var appUserModelId = ReadExtendedProperty(app, "System.AppUserModel.ID");
                    if (Path.IsPathRooted(applicationId) && Path.HasExtension(applicationId) &&
                        !string.Equals(Path.GetExtension(applicationId), ".exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var executablePath = Path.IsPathRooted(applicationId) &&
                                         string.Equals(Path.GetExtension(applicationId), ".exe", StringComparison.OrdinalIgnoreCase)
                        ? applicationId
                        : "";
                    var processName = string.IsNullOrWhiteSpace(executablePath)
                        ? GetProcessName(applicationId)
                        : Path.GetFileNameWithoutExtension(executablePath);
                    if (string.IsNullOrWhiteSpace(processName) && string.IsNullOrWhiteSpace(appUserModelId))
                        continue;

                    AddOrMerge(choices, new AppChoice(
                        displayName,
                        processName,
                        executablePath,
                        string.IsNullOrWhiteSpace(appUserModelId) ? applicationId : appUserModelId,
                        applicationId));
                }
                catch (COMException)
                {
                    // Apps can be removed while Explorer's virtual folder is being enumerated.
                }
                finally
                {
                    ReleaseComObject(item);
                }
            }
        }
        finally
        {
            ReleaseComObject(items);
            ReleaseComObject(folder);
            ReleaseComObject(shell);
        }
    }

    private static void AddUninstallEntries(List<AppChoice> choices)
    {
        var roots = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, path) in roots)
        {
            using var root = hive.OpenSubKey(path);
            if (root is null)
                continue;

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                using var appKey = root.OpenSubKey(subKeyName);
                if (appKey is null ||
                    appKey.GetValue("SystemComponent") is int systemComponent && systemComponent == 1 ||
                    appKey.GetValue("NoDisplay") is int noDisplay && noDisplay == 1 ||
                    !string.IsNullOrWhiteSpace(appKey.GetValue("ParentKeyName") as string))
                    continue;

                var displayName = (appKey.GetValue("DisplayName") as string)?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                    continue;

                var executablePath = GetExecutablePath(appKey.GetValue("DisplayIcon") as string ?? "");
                AddOrMerge(choices, new AppChoice(
                    displayName,
                    string.IsNullOrWhiteSpace(executablePath) ? "" : Path.GetFileNameWithoutExtension(executablePath),
                    executablePath,
                    "",
                    ""));
            }
        }
    }

    private static string GetExecutablePath(string displayIcon)
    {
        var value = displayIcon.Trim();
        if (value.Length == 0)
            return "";

        if (value.StartsWith('"'))
        {
            var closingQuote = value.IndexOf('"', 1);
            if (closingQuote > 1)
                value = value[1..closingQuote];
        }
        else
        {
            var iconIndex = value.LastIndexOf(',');
            if (iconIndex > 0 && int.TryParse(value[(iconIndex + 1)..], out _))
                value = value[..iconIndex];
        }

        return string.Equals(Path.GetExtension(value), ".exe", StringComparison.OrdinalIgnoreCase) &&
               Path.IsPathRooted(value)
            ? value
            : "";
    }

    private static string ReadExtendedProperty(dynamic app, string propertyName)
    {
        try
        {
            return (string?)app.ExtendedProperty(propertyName) ?? "";
        }
        catch (COMException)
        {
            return "";
        }
    }

    private static string GetProcessName(string applicationId)
    {
        if (string.Equals(applicationId, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase))
            return "explorer";

        if (applicationId.Contains('!'))
        {
            var packageName = applicationId[..applicationId.IndexOf('!')].Split('_')[0];
            var separator = packageName.LastIndexOf('.');
            return separator >= 0 ? packageName[(separator + 1)..] : packageName;
        }

        if (applicationId.StartsWith("::", StringComparison.Ordinal) ||
            applicationId.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return "";

        var executableName = Path.GetFileNameWithoutExtension(applicationId);
        if (!string.IsNullOrWhiteSpace(executableName) &&
            string.Equals(Path.GetExtension(applicationId), ".exe", StringComparison.OrdinalIgnoreCase))
            return executableName;

        var executableMarker = applicationId.IndexOf(".EXE", StringComparison.OrdinalIgnoreCase);
        if (executableMarker > 0)
        {
            var prefix = applicationId[..executableMarker];
            var separator = prefix.LastIndexOf('.');
            return separator >= 0 ? prefix[(separator + 1)..] : prefix;
        }

        var firstPart = applicationId.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return firstPart ?? applicationId;
    }

    private static void AddOrMerge(List<AppChoice> choices, AppChoice incoming)
    {
        var index = choices.FindIndex(choice =>
            string.Equals(choice.DisplayName, incoming.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            choices.Add(incoming);
            return;
        }

        var current = choices[index];
        var packagedApp = current.AppUserModelId.Contains('!') || incoming.AppUserModelId.Contains('!');
        choices[index] = current with
        {
            ProcessName = packagedApp
                ? GetProcessName(incoming.AppUserModelId.Contains('!') ? incoming.AppUserModelId : current.AppUserModelId)
                :
                string.IsNullOrWhiteSpace(current.ProcessName) ? incoming.ProcessName : current.ProcessName,
            ExecutablePath = packagedApp ? "" :
                string.IsNullOrWhiteSpace(current.ExecutablePath) ? incoming.ExecutablePath : current.ExecutablePath,
            AppUserModelId = string.IsNullOrWhiteSpace(current.AppUserModelId) ? incoming.AppUserModelId : current.AppUserModelId,
            ApplicationId = string.IsNullOrWhiteSpace(current.ApplicationId) ? incoming.ApplicationId : current.ApplicationId
        };
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }
}
