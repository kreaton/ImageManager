using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>The SQL pane: read-only queries on the database, typed or chosen from examples.</summary>
public partial class SqlPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>.</summary>
    private IWorkspace? _workspace;

    /// <summary>Counts the queries, so the answer to an earlier one isn't shown over a later one's.</summary>
    private int _run;

    private static readonly (string Name, string Sql)[] Examples =
    [
        ("Photos per place and year", """
            SELECT country, region, place, substr(best_date, 1, 4) AS year, COUNT(*) AS files
            FROM file_view WHERE place IS NOT NULL GROUP BY 1, 2, 3, 4 ORDER BY year, files DESC
            """),
        ("Photos per camera and year", """
            SELECT make, model, substr(best_date, 1, 4) AS year, COUNT(*) AS files
            FROM file_view WHERE model IS NOT NULL GROUP BY make, model, year ORDER BY year, files DESC
            """),
        ("Furthest from a known place", """
            SELECT path, latitude, longitude, place, country, distance_km FROM file_view
            WHERE distance_km IS NOT NULL ORDER BY distance_km DESC LIMIT 200
            """),
        ("Every date found in a file", """
            SELECT f.path, d.source, d.value FROM file_dates d JOIN files f ON f.id = d.file_id
            WHERE f.id = (SELECT id FROM files WHERE kind = 'image' LIMIT 1)
            """),
        ("Photos whose file dates differ from when they were taken", """
            SELECT path, best_date, best_date_source, created_utc, modified_utc FROM file_view
            WHERE best_date_source NOT IN ('file_created', 'file_modified')
              AND abs(julianday(best_date, 'utc') - julianday(modified_utc)) > 1 LIMIT 1000
            """),
        ("Longest videos", """
            SELECT path, duration, width, height, size FROM file_view WHERE kind = 'video' ORDER BY duration DESC LIMIT 100
            """),
        ("Music by artist", """
            SELECT artist, COUNT(*) AS tracks, COUNT(DISTINCT album) AS albums, ROUND(SUM(duration) / 3600, 1) AS hours
            FROM media_meta WHERE artist IS NOT NULL GROUP BY artist ORDER BY tracks DESC
            """),
        ("Same name in several folders", """
            SELECT name, COUNT(*) AS copies, group_concat(directory, ' | ') AS folders FROM files
            GROUP BY lower(name) HAVING COUNT(*) > 1 ORDER BY copies DESC LIMIT 500
            """),
        ("Files not modified for 5 years", """
            SELECT path, size, modified_utc FROM files WHERE modified_utc < date('now', '-5 years') ORDER BY size DESC LIMIT 500
            """),
        ("Scan history", "SELECT s.*, r.path FROM scans s JOIN roots r ON r.id = s.root_id ORDER BY s.id DESC"),
    ];

    public SqlPane()
    {
        InitializeComponent();
        foreach (var (name, _) in Examples)
            ExamplesBox.Items.Add(name);
        ResultGrid.AutoGeneratingColumn += OnColumn;
    }

    /// <summary>Connects the pane to its window.</summary>
    public void Attach(IWorkspace workspace) => _workspace = workspace;

    /// <summary>Empties the result, which is from another database.</summary>
    public void Clear()
    {
        _run++;
        ResultGrid.ItemsSource = null;
        StatusText.Text = "";
    }

    private void OnExampleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ExamplesBox.SelectedIndex < 0)
            return;
        SqlBox.Text = Examples[ExamplesBox.SelectedIndex].Sql;
        Run();
    }

    private void OnSqlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Run();
        }
    }

    private void OnRun(object sender, RoutedEventArgs e) => Run();

    private async void Run()
    {
        if (_workspace is not { HasDatabase: true } workspace)
            return;
        var run = ++_run;
        var database = workspace.Database;
        var sql = SqlBox.Text;
        StatusText.Text = "Running...";
        var clock = Stopwatch.StartNew();
        try
        {
            var table = await Task.Run(() =>
            {
                using var statistics = new Statistics(database);
                return statistics.RunSql(sql);
            });
            if (run != _run)
                return;
            ResultGrid.ItemsSource = table.DefaultView;
            StatusText.Text = $"{table.Rows.Count:N0} rows{(table.Rows.Count >= 10_000 ? " (the first 10,000)" : "")} in {clock.ElapsedMilliseconds:N0} ms";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            if (run != _run)
                return;
            ResultGrid.ItemsSource = null;
            StatusText.Text = ex.Message;
        }
    }

    /// <summary>
    /// Column names such as "COUNT(*)" or "file_id" don't work as binding paths or headers (an underscore is an access key),
    /// so columns bind by index and show their name as plain text.
    /// </summary>
    private void OnColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (ResultGrid.ItemsSource is not System.Data.DataView view)
            return;
        var index = view.Table!.Columns.IndexOf(e.PropertyName);
        e.Column = new DataGridTextColumn
        {
            Header = new TextBlock { Text = e.PropertyName },
            Binding = new System.Windows.Data.Binding($"[{index}]"),
            SortMemberPath = e.PropertyName,
            MaxWidth = 600,
        };
    }
}
