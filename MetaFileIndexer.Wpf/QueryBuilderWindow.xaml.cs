using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    protected void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A heading in the column list.</summary>
public sealed record ColumnGroupItem(string Name);

/// <summary>A column in the list; ticking it adds a condition for it.</summary>
public sealed class ColumnItem(ViewColumn column) : Notifier
{
    private bool _isChecked;
    public ViewColumn Column { get; } = column;
    public string TypeName => Column.Type switch { ColumnType.Number => "number", ColumnType.Date => "date", _ => "text" };

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }
}

/// <summary>One condition being edited.</summary>
public sealed class ClauseItem : Notifier
{
    private ConditionOperator _operator;
    private string? _value;

    public ClauseItem(ViewColumn column)
    {
        Column = column;
        Operators = ConditionBuilder.OperatorsFor(column.Type);
        // Columns with a short list of values (kind, country...) are mostly matched exactly; the rest by part.
        _operator = column.SuggestValues && column.Type == ColumnType.Text && column.Name is not ("quality" or "problem")
            ? ConditionBuilder.Is : Operators[0];
    }

    public ViewColumn Column { get; }
    public IReadOnlyList<ConditionOperator> Operators { get; }
    public ObservableCollection<string> Suggestions { get; } = [];
    public bool SuggestionsLoaded { get; set; }

    public ConditionOperator Operator
    {
        get => _operator;
        set
        {
            Set(ref _operator, value);
            Changed(nameof(NeedsValue));
        }
    }

    public string? Value
    {
        get => _value;
        set => Set(ref _value, value);
    }

    public bool NeedsValue => Operator.NeedsValue;

    public string ValueHint => Column.Type switch
    {
        ColumnType.Number => "A number",
        ColumnType.Date => "The start of a date: 2021, 2021-03 or 2021-03-14",
        _ => Column.SuggestValues ? "Type a value, or open the list for the most common ones" : "Type a value; case doesn't matter",
    };

    public Core.Condition ToCondition() => new(Column, Operator, Value);
}

/// <summary>
/// Builds the SQL condition of the Files tab's SQL filter. Ticking a column adds a condition for it; each condition picks a
/// comparison and a value, and the SQL is shown as it is built. A condition already in the box is kept as it is.
/// </summary>
public partial class QueryBuilderWindow : Window
{
    private readonly string _database;
    private readonly ObservableCollection<ClauseItem> _clauses = [];
    private readonly List<ColumnItem> _columns = [];
    private bool _syncing, _ready;

    /// <summary>The condition to use, when the window closes with OK.</summary>
    public string Condition { get; private set; } = "";

    public QueryBuilderWindow(string database, string? current)
    {
        InitializeComponent();
        _database = database;

        var items = new List<object>();
        foreach (var group in ConditionBuilder.Columns.GroupBy(c => c.Group))
        {
            items.Add(new ColumnGroupItem(group.Key));
            foreach (var column in group)
            {
                var item = new ColumnItem(column);
                item.PropertyChanged += OnColumnTicked;
                _columns.Add(item);
                items.Add(item);
            }
        }
        ColumnList.ItemsSource = items;
        ClauseList.ItemsSource = _clauses;
        _clauses.CollectionChanged += (_, _) => Update();

        if (!string.IsNullOrWhiteSpace(current))
        {
            ExtraBox.Text = current.Trim();
            ExtraPanel.Visibility = Visibility.Visible;
        }
        _ready = true;
        Update();
    }

    private void OnColumnTicked(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || sender is not ColumnItem item || e.PropertyName != nameof(ColumnItem.IsChecked))
            return;
        if (item.IsChecked)
            Add(item.Column);
        else
            foreach (var clause in _clauses.Where(c => c.Column == item.Column).ToList())
                _clauses.Remove(clause);
    }

    private void Add(ViewColumn column, int? at = null)
    {
        var clause = new ClauseItem(column);
        clause.PropertyChanged += (_, _) => Update();
        _clauses.Insert(at ?? _clauses.Count, clause);
    }

    private void OnDuplicate(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ClauseItem clause)
            Add(clause.Column, _clauses.IndexOf(clause) + 1);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ClauseItem clause)
            return;
        _clauses.Remove(clause);
        if (_clauses.All(c => c.Column != clause.Column) && _columns.FirstOrDefault(c => c.Column == clause.Column) is { } item)
        {
            _syncing = true;
            item.IsChecked = false;
            _syncing = false;
        }
    }

    private void OnRemoveExtra(object sender, RoutedEventArgs e)
    {
        ExtraBox.Text = "";
        ExtraPanel.Visibility = Visibility.Collapsed;
    }

    private void OnExtraChanged(object sender, TextChangedEventArgs e) => Update();

    private void OnCombineChanged(object sender, RoutedEventArgs e) => Update();

    /// <summary>Fills a value list with the column's most common values the first time it is opened.</summary>
    private async void OnValuesOpened(object? sender, EventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ClauseItem { SuggestionsLoaded: false } clause || !clause.Column.SuggestValues)
            return;
        clause.SuggestionsLoaded = true;
        try
        {
            var values = await Task.Run(() => ConditionBuilder.CommonValues(_database, clause.Column));
            foreach (var value in values)
                clause.Suggestions.Add(value);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            ResultText.Text = "Can't read the values: " + ex.Message;
        }
    }

    private (string Sql, List<string> Errors) Build() =>
        ConditionBuilder.Combine(_clauses.Select(c => c.ToCondition()), AllBox.IsChecked == true,
            ExtraPanel.Visibility == Visibility.Visible ? ExtraBox.Text : null);

    private void Update()
    {
        if (!_ready) // the radio buttons and text boxes raise events while the window is still being built
            return;
        var (sql, errors) = Build();
        SqlBox.Text = sql;
        EmptyHint.Visibility = _clauses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultText.Text = errors.Count > 0 ? "Left out until it has a value: " + string.Join("; ", errors)
            : sql.Length == 0 ? "No condition: every file matches." : "";
    }

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        var (sql, _) = Build();
        ResultText.Text = "Counting...";
        try
        {
            var count = await Task.Run(() => ConditionBuilder.Count(_database, sql));
            ResultText.Text = $"{count:N0} file{(count == 1 ? "" : "s")} match{(count == 1 ? "es" : "")}.";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            ResultText.Text = "Not a valid condition: " + ex.Message;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var (sql, errors) = Build();
        if (errors.Count > 0 && MessageBox.Show(this, string.Join("\n", errors) + "\n\nUse the condition without these?", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Condition = sql;
        DialogResult = true;
    }
}
