using Velopack;

namespace MetaFileIndexer.Wpf;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Must be the first thing to run: handles Velopack's install/update/uninstall hooks
        // and may exit the process. Don't swallow exceptions here.
        VelopackApp.Build().Run();

        // Data from versions before 0.1.6 sat in the install folder, which uninstalling removes.
        Core.AppFolders.MoveLegacyData();

        // Check GitHub for a newer version in the background; it installs after the app closes.
        BackgroundUpdate.Start(BuildInfo.RepoUrl, prerelease: BuildInfo.IsPreRelease);

        var app = new App();
        app.InitializeComponent();
        app.Run();

        BackgroundUpdate.ApplyOnExit();
    }
}
