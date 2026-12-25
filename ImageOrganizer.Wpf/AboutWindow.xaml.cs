using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace ImageOrganizer.Wpf;

public partial class AboutWindow : Window
{
    private const string RepoUrl = BuildInfo.RepoUrl;

    public AboutWindow()
    {
        InitializeComponent();

        // An .ico holds several sizes; take the largest so the icon stays sharp at 64 px
        var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/ImageOrganizer.ico"),
            BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        AppIcon.Source = decoder.Frames.MaxBy(f => f.PixelWidth);

        VersionText.Text = BuildInfo.Display;
        RepoLink.NavigateUri = new Uri(RepoUrl);
        RepoLinkText.Text = RepoUrl.Replace("https://", "");
    }

    private void OnRepoLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        if (!Updater.IsAvailable)
        {
            MessageBox.Show(this, "Updates are only available in the installed app.", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // This window can be closed while it waits for GitHub, so it holds on to the main window.
        Window mainWindow = Owner;
        UpdateButton.IsEnabled = false;
        try
        {
            if (await Updater.DownloadLatestAsync() is not { } update)
            {
                MessageBox.Show(this, "You have the latest version.", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (Updater.IsAnotherCopyRunning())
            {
                MessageBox.Show(this,
                    $"Version {update.Version} is ready. It installs when you close all open copies of the app.",
                    "Check for updates", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                $"Version {update.Version} is ready. Do you want to restart the app and install it now?\n\nIf you choose No, it installs when you close the app.",
                "Check for updates", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
                Updater.CloseAndInstall(mainWindow);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Update failed: {ex.Message}", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }
}
