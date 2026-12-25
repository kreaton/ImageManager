using System.Diagnostics;
using System.Windows;
using Velopack;

namespace ImageOrganizer.Wpf;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Must be the first thing to run: handles Velopack's install/update/uninstall hooks
        // and may exit the process. Don't swallow exceptions here.
        // It installs an update that was downloaded earlier, but not while another copy is open: that would close it.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(!Updater.IsAnotherCopyRunning())
            .Run();

        if (AnotherIsOpen() && MessageBox.Show(
                "Image Organizer is already open.\n\n" +
                "Both windows share the same settings, and the one closed last overwrites what the other saved: " +
                "the database, recent folders and options.\n\nOpen another one anyway?",
                "Image Organizer", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        // From the app's earlier names, and from versions before 0.1.6, which kept it in the install folder.
        Core.AppFolders.MoveLegacyData();

        // Check GitHub for a newer version in the background; it installs after the app closes.
        Updater.Start(BuildInfo.RepoUrl, prerelease: BuildInfo.IsPreRelease);

        var app = new App();
        app.InitializeComponent();
        app.Run();

        Updater.InstallOnExit();
    }

    /// <summary>
    /// Whether this user has another Image Organizer window. Looks at the processes rather than a mutex, so versions
    /// from before this check count too; one without a window is starting or closing.
    /// </summary>
    private static bool AnotherIsOpen()
    {
        using var self = Process.GetCurrentProcess();
        var found = false;
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
            using (other)
            {
                try
                {
                    found |= other.Id != self.Id && other.SessionId == self.SessionId && other.MainWindowHandle != 0;
                }
                catch (InvalidOperationException)
                {
                    // It closed meanwhile.
                }
            }
        return found;
    }
}
