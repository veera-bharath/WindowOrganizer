using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowOrganizer;

internal static class WindowPositioner
{
    private const uint DwmaExtendedFrameBounds = 9;
    private const int SwRestore = 9;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;

    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly IntPtr HwndNotTopmost = new(-2);

    public static IReadOnlyList<OpenAppWindow> GetOpenWindows()
    {
        var windows = new List<OpenAppWindow>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle) || (GetExtendedStyle(handle) & WsExToolWindow) != 0)
                return true;

            var title = ReadWindowTitle(handle);
            if (string.IsNullOrWhiteSpace(title))
                return true;

            GetWindowThreadProcessId(handle, out var processId);
            if (processId == 0)
                return true;

            try
            {
                using var process = Process.GetProcessById((int)processId);
                var processName = process.ProcessName;
                if (string.Equals(processName, "WindowOrganizer", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(processName, "windows-organizer", StringComparison.OrdinalIgnoreCase))
                    return true;

                var executablePath = "";
                try
                {
                    executablePath = process.MainModule?.FileName ?? "";
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }

                windows.Add(new OpenAppWindow(
                    handle,
                    processName,
                    executablePath,
                    ReadProcessAppUserModelId((int)processId),
                    title));
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // A window can disappear between enumeration and resolving its process.
            }

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    public static PlacementResult Position(
        WindowSlot slot,
        System.Drawing.Rectangle target,
        ISet<IntPtr> alreadyUsed,
        IReadOnlyList<OpenAppWindow> runningWindows)
    {
        var appName = string.IsNullOrWhiteSpace(slot.ApplicationName)
            ? slot.ProcessName
            : slot.ApplicationName;
        if (string.IsNullOrWhiteSpace(appName))
            return new PlacementResult(false, false, "Choose an installed app for every window before applying.");
        if (target.Width <= 0 || target.Height <= 0)
            return new PlacementResult(false, false, $"Could not place {appName}: its target area has no usable size.");

        var appWindows = runningWindows
            .Where(window => Matches(slot, window))
            .ToList();
        if (appWindows.Count == 0)
        {
            return new PlacementResult(true, true, $"Skipped {appName}: it is not currently running.");
        }

        var windows = appWindows.Where(window => !alreadyUsed.Contains(window.Handle)).ToList();
        if (windows.Count == 0)
            return new PlacementResult(true, true, $"Skipped {appName}: all open windows are already assigned.");

        var candidate = windows.FirstOrDefault(window => !IsIconic(window.Handle));
        if (candidate.Handle == IntPtr.Zero)
            candidate = windows.FirstOrDefault();
        var handle = candidate.Handle;
        if (handle == IntPtr.Zero)
            return new PlacementResult(true, true, $"Skipped {appName}: no unused window is open.");

        ShowWindow(handle, SwRestore);
        if (!GetWindowRect(handle, out var windowRect) ||
            DwmGetWindowAttribute(handle, DwmaExtendedFrameBounds, out var frameRect, Marshal.SizeOf<RECT>()) != 0)
            return new PlacementResult(false, false, $"Could not read the window bounds for {appName}.");

        var leftInset = frameRect.Left - windowRect.Left;
        var topInset = frameRect.Top - windowRect.Top;
        var rightInset = windowRect.Right - frameRect.Right;
        var bottomInset = windowRect.Bottom - frameRect.Bottom;
        if (!SetWindowPos(
                handle,
                HwndTop,
                target.X - leftInset,
                target.Y - topInset,
                target.Width + leftInset + rightInset,
                target.Height + topInset + bottomInset,
                SwpNoActivate | SwpShowWindow))
            return new PlacementResult(false, false,
                $"Windows could not move {appName}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");

        SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0,
            SwpNoActivate | SwpShowWindow | SwpNoMove | SwpNoSize);
        BringToFront(handle);
        alreadyUsed.Add(handle);
        return new PlacementResult(true, false, $"Placed {appName}.");
    }

    private static bool Matches(WindowSlot slot, OpenAppWindow window)
    {
        if (IsFileExplorer(slot))
            return string.Equals(window.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(slot.AppUserModelId) &&
            string.Equals(slot.AppUserModelId, window.AppUserModelId, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(slot.ExecutablePath) &&
            string.Equals(slot.ExecutablePath, window.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(slot.ProcessName) &&
            string.Equals(slot.ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase))
            return true;

        return (string.IsNullOrWhiteSpace(slot.ProcessName) ||
                (!string.IsNullOrWhiteSpace(slot.AppUserModelId) && slot.AppUserModelId.Contains('!'))) &&
               string.IsNullOrWhiteSpace(slot.ExecutablePath) &&
               string.Equals(slot.ApplicationName, window.Title, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFileExplorer(WindowSlot slot)
    {
        return string.Equals(slot.ApplicationName, "File Explorer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(slot.ApplicationId, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(slot.AppUserModelId, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadProcessAppUserModelId(int processId)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (process == IntPtr.Zero)
            return "";

        try
        {
            uint length = 0;
            if (GetApplicationUserModelId(process, ref length, null) != ErrorInsufficientBuffer || length == 0)
                return "";

            var value = new StringBuilder((int)length);
            return GetApplicationUserModelId(process, ref length, value) == 0 ? value.ToString() : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string ReadWindowTitle(IntPtr handle)
    {
        var length = GetWindowTextLength(handle);
        if (length <= 0)
            return "";
        var title = new StringBuilder(length + 1);
        return GetWindowText(handle, title, title.Capacity) > 0 ? title.ToString() : "";
    }

    private static long GetExtendedStyle(IntPtr handle)
    {
        return Environment.Is64BitProcess
            ? GetWindowLongPtr64(handle, GwlExStyle).ToInt64()
            : GetWindowLong32(handle, GwlExStyle);
    }

    private static void BringToFront(IntPtr handle)
    {
        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                       AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
                AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowTextLength(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr handle, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr handle, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr handle, out RECT rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr handle, uint attribute, out RECT value, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder? applicationUserModelId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachFlag);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool BringWindowToTop(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr handle);

}

internal readonly record struct OpenAppWindow(
    IntPtr Handle,
    string ProcessName,
    string ExecutablePath,
    string AppUserModelId,
    string Title);

internal readonly record struct PlacementResult(bool Success, bool Skipped, string Message);
