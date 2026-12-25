using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>The Log pane: what was changed in this session.</summary>
public partial class LogPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>.</summary>
    private IWorkspace? _workspace;

    public LogPane() => InitializeComponent();

    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");

    /// <summary>Connects the pane to its window.</summary>
    public void Attach(IWorkspace workspace) => _workspace = workspace;

    public void Add(IEnumerable<string> lines, string? heading)
    {
        var sb = new StringBuilder();
        if (heading is not null)
            sb.AppendLine($"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} {heading}");
        foreach (var line in lines)
            sb.AppendLine(line);
        LinesBox.AppendText(sb.ToString());
        LinesBox.ScrollToEnd();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save the log",
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = $"ImageOrganizer log {DateTime.Now:yyyy-MM-dd HHmm}.txt",
        };
        if (dialog.ShowDialog(Workspace.Window) == true)
            Workspace.SaveText(dialog.FileName, LinesBox.Text);
    }

    private void OnClear(object sender, RoutedEventArgs e) => LinesBox.Clear();
}
