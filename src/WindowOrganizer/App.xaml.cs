using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace WindowOrganizer;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length == 0)
        {
            AppDataPaths.Initialize();
            new MainWindow().Show();
            return;
        }
        AttachParentConsole();
        if (!ProfileCommandRunner.TryParse(e.Args, out var profileName, out var error))
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(ProfileCommandRunner.Usage);
            Shutdown(2);
            return;
        }

        if (profileName is null)
        {
            Console.WriteLine(ProfileCommandRunner.Usage);
            Shutdown(0);
            return;
        }

        var result = ProfileCommandRunner.Apply(profileName);
        (result.ExitCode == 0 ? Console.Out : Console.Error).WriteLine(result.Message);
        Shutdown(result.ExitCode);
    }

    private static void AttachParentConsole()
    {
        if (!AttachConsole(AttachParentProcess))
            return;

        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
    }

    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
}
