using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Lists the observed changes, the newest first.</summary>
public sealed class EventsView : UserControl
{
    private static readonly IBrush PaleBrush = new SolidColorBrush(Color.Parse("#57606A"));

    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single | SelectionMode.Toggle, Background = Brushes.White };
    private readonly TextBlock _hint = new()
    {
        Text = "No changes yet. Run a Git command in this repository and its effect appears here.",
        Foreground = PaleBrush, Margin = new Thickness(14, 8), TextWrapping = TextWrapping.Wrap
    };
    private ImmutableArray<RepositoryEvent> _events = [];
    private bool _isUpdating;

    public EventsView()
    {
        _list.ItemTemplate = new FuncDataTemplate<RepositoryEvent>((item, _) => item is null ? null : CreateRow(item));
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(14, 3)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) }
        });
        _list.SelectionChanged += (_, _) => { if (!_isUpdating) SelectedEventChanged?.Invoke(SelectedEvent); };
        Content = new Panel { Children = { _list, _hint } };
    }

    /// <summary>Raised if the user selects another event or none.</summary>
    public event Action<RepositoryEvent?>? SelectedEventChanged;

    internal RepositoryEvent? SelectedEvent
    {
        get => _list.SelectedItem as RepositoryEvent;
        set => _list.SelectedItem = value;
    }

    internal ImmutableArray<RepositoryEvent> Events => _events;

    public void Show(ImmutableArray<RepositoryEvent> events)
    {
        if (events == _events) return;
        _events = events;
        _hint.IsVisible = events.IsEmpty;
        var selected = SelectedEvent;
        _isUpdating = true;
        _list.ItemsSource = events;
        // The same object is still part of the list, unless it was one of the oldest.
        _list.SelectedItem = selected is not null && events.Any(item => ReferenceEquals(item, selected)) ? selected : null;
        _isUpdating = false;
        if (selected is not null && SelectedEvent is null) SelectedEventChanged?.Invoke(null);
        if (events.Length > 0 && SelectedEvent is null) _list.ScrollIntoView(0);
    }

    private static DockPanel CreateRow(RepositoryEvent item)
    {
        var time = new TextBlock
        {
            Text = item.When.ToString("HH:mm:ss", CultureInfo.InvariantCulture), Foreground = PaleBrush, Margin = new Thickness(0, 0, 12, 0)
        };
        DockPanel.SetDock(time, Dock.Left);
        return new DockPanel { Children = { time, new TextBlock { Text = DetailsView.Clean(item.Text), TextWrapping = TextWrapping.Wrap } } };
    }
}
