using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>Opens files and folders in Windows.</summary>
internal static class Shell
{
    /// <summary>Opens a file in its default program, or shows it in Explorer when it has none.</summary>
    public static void Open(string path)
    {
        if (!File.Exists(path))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            ShowInExplorer(path);
        }
    }

    public static void ShowInExplorer(string path)
    {
        if (File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path))
            Process.Start("explorer.exe", $"\"{path}\"");
    }
}
