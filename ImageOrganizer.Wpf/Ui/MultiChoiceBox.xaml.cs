using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>
/// A box for several values: type them, or tick them in the list that drops down. The text is what counts
/// (see <see cref="ChoiceList"/>); the ticks follow it, so a typed value that isn't in the list works too.
/// </summary>
public partial class MultiChoiceBox : UserControl
{
    private List<string> _values = [];

    public MultiChoiceBox() => InitializeComponent();

    public string Text
    {
        get => Box.Text;
        set => Box.Text = value;
    }

    /// <summary>What is chosen, written the same way however it was typed; null when nothing is, so every file fits.</summary>
    public string? Choices => ChoiceList.Parse(Text) is { Values.Count: > 0 } choices ? choices.ToString() : null;

    /// <summary>The values to offer, in this order. What is chosen stays.</summary>
    public void SetChoices(IEnumerable<string> values)
    {
        _values = values.ToList();
        if (List.IsOpen)
            FillList();
    }

    private void FillList()
    {
        Boxes.Children.Clear();
        foreach (var value in _values)
        {
            // In a TextBlock, because a string would lose its first _ as an access key.
            var box = new CheckBox { Content = new TextBlock { Text = value }, Tag = value };
            box.Click += (_, _) => Text = ChoiceList.Parse(Text).With(value, box.IsChecked == true).ToString();
            Boxes.Children.Add(box);
        }
        ShowTicks();
    }

    private void ShowTicks()
    {
        var choices = ChoiceList.Parse(Text);
        ExceptBox.IsChecked = choices.Except;
        foreach (var box in Boxes.Children.OfType<CheckBox>())
            box.IsChecked = choices.Values.Contains((string)box.Tag);
    }

    private void OnExcept(object sender, RoutedEventArgs e) =>
        Text = (ChoiceList.Parse(Text) with { Except = ExceptBox.IsChecked == true }).ToString();

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (List.IsOpen)
            ShowTicks();
    }

    private void OnOpen(object sender, RoutedEventArgs e) => List.IsOpen = true;

    private void OnListOpened(object? sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = false;
        FillList();
        ExceptBox.Focus();
    }

    private void OnListClosed(object? sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = true;
        if (Keyboard.FocusedElement is null || List.IsKeyboardFocusWithin)
            Box.Focus();
    }

    /// <summary>Down and F4 open the list, as in a drop-down.</summary>
    private void OnBoxKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.System ? e.SystemKey : e.Key) is not (Key.Down or Key.F4) || (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey == Key.F4))
            return;
        e.Handled = true;
        List.IsOpen = true;
    }

    /// <summary>Esc and F4 close the list, and Enter does too and then searches, since the box gets the key as well.</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Escape or Key.F4 or Key.Enter))
            return;
        e.Handled = true;
        List.IsOpen = false;
        Box.Focus();
        if (e.Key == Key.Enter && PresentationSource.FromVisual(this) is { } source)
            RaiseEvent(new KeyEventArgs(e.KeyboardDevice, source, e.Timestamp, Key.Enter) { RoutedEvent = KeyDownEvent });
    }
}
