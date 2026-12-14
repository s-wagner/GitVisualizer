using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <param name="Status">Null if the file has no status to display.</param>
/// <param name="IsMarked">The file has just changed.</param>
internal sealed record FileItem(string Path, FileChangeKind? Status, bool IsMarked, string? OldPath = null, bool IsSubmodule = false);

/// <param name="Title">Displayed above the files, null for none.</param>
/// <param name="Files">Sorted by path.</param>
internal sealed record FileSection(string? Title, IReadOnlyList<FileItem> Files);

/// <param name="Folder">Identifies the folder if the row is one, otherwise null.</param>
internal sealed record FileRow(string Text, string Note, int Depth, FileChangeKind? Status, bool IsMarked, string? Folder = null, bool IsExpanded = false, bool IsTitle = false);

/// <summary>List of files. Sections with many files are grouped by folders.</summary>
internal sealed class FileListView : UserControl
{
    public const int MaxSingleFiles = 200;

    private const string MarkedClass = "marked";
    private const string MarkingClass = "marking";

    private static readonly IBrush PaleBrush = new SolidColorBrush(Color.Parse("#57606A"));
    private static readonly IBrush MarkBrush = new SolidColorBrush(Color.Parse("#FFD8A8"));
    private static readonly ImmutableDictionary<FileChangeKind, IBrush> StatusBrushes = new Dictionary<FileChangeKind, string>
    {
        [FileChangeKind.Added] = "#116329", [FileChangeKind.Modified] = "#7D4E00", [FileChangeKind.Deleted] = "#A40E26",
        [FileChangeKind.Renamed] = "#0550AE", [FileChangeKind.Conflicted] = "#A40E26"
    }.ToImmutableDictionary(pair => pair.Key, pair => (IBrush)new SolidColorBrush(Color.Parse(pair.Value)));

    private readonly ListBox _list = new() { Background = Brushes.White };
    private readonly HashSet<string> _expanded = [];
    private IReadOnlyList<FileSection> _sections = [];

    public FileListView(string name)
    {
        AutomationProperties.SetName(_list, name);
        _list.ItemTemplate = new FuncDataTemplate<FileRow>((row, _) => row is null ? null : CreateRow(row));
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(PaddingProperty, new Thickness(0)), new Setter(MinHeightProperty, 0.0) }
        });
        _list.Styles.Add(new Style(x => x.OfType<ListBox>().Class(MarkingClass).Descendant().OfType<Border>().Class(MarkedClass))
        {
            Setters = { new Setter(Border.BackgroundProperty, MarkBrush) }
        });
        _list.Tapped += (_, e) => Toggle((e.Source as StyledElement)?.DataContext as FileRow, isKey: false);
        // The list itself uses these keys for the selection.
        _list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || _list.SelectedItem is not FileRow { Folder: not null } row) return;
            Toggle(row, isKey: true);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Content = _list;
    }

    /// <summary>Changed files are only emphasized while this is true.</summary>
    public bool IsMarking
    {
        get => _list.Classes.Contains(MarkingClass);
        set => _list.Classes.Set(MarkingClass, value);
    }

    internal IReadOnlyList<FileRow> Rows { get; private set; } = [];

    /// <param name="isOther">True if the files have nothing to do with the previous ones.</param>
    public void Show(IReadOnlyList<FileSection> sections, bool isOther)
    {
        if (isOther) _expanded.Clear();
        _sections = sections;
        var offset = _list.Scroll?.Offset ?? default;
        ShowRows();
        if (Rows.Select((row, i) => (row, i)).FirstOrDefault(item => item.row.IsMarked) is { row: not null } marked) _list.ScrollIntoView(marked.i);
        else if (_list.Scroll is { } scroll) scroll.Offset = isOther ? default : offset;
    }

    private void Toggle(FileRow? row, bool isKey)
    {
        if (row?.Folder is not { } folder) return;
        if (!_expanded.Remove(folder)) _expanded.Add(folder);
        ShowRows();
        var index = Rows.TakeWhile(other => other.Folder != folder).Count();
        _list.SelectedIndex = index;
        // The row was replaced, so without this the next key would have no effect.
        Dispatcher.UIThread.Post(() => _list.ContainerFromIndex(index)?.Focus(isKey ? NavigationMethod.Directional : NavigationMethod.Pointer));
    }

    private void ShowRows()
    {
        var rows = new List<FileRow>();
        for (var i = 0; i < _sections.Count; i++)
        {
            var (title, files) = _sections[i];
            if (title is not null) rows.Add(new FileRow(title, "", 0, null, false, IsTitle: true));
            if (files.Count > MaxSingleFiles) AddFolder(rows, files, $"{i}:", 0, 0);
            else rows.AddRange(files.Select(file => CreateFileRow(file, 0, 0)));
        }
        Rows = rows;
        _list.ItemsSource = rows;
    }

    /// <param name="length">Length of the path of the folder, including the slash at the end.</param>
    private void AddFolder(List<FileRow> rows, IEnumerable<FileItem> files, string key, int length, int depth)
    {
        var groups = files.GroupBy(file => file.Path.IndexOf('/', length) is var end && end < 0 ? "" : file.Path[length..(end + 1)])
            .OrderBy(group => group.Key.Length == 0 ? 1 : 0).ThenBy(group => group.Key, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group.Key.Length == 0)
            {
                rows.AddRange(group.Select(file => CreateFileRow(file, length, depth)));
                continue;
            }
            var folder = key + group.Key;
            var isExpanded = _expanded.Contains(folder);
            rows.Add(new FileRow(group.Key, Summarize(group), depth, null, group.Any(file => file.IsMarked), folder, isExpanded));
            if (isExpanded) AddFolder(rows, group, folder, length + group.Key.Length, depth + 1);
        }
    }

    private static FileRow CreateFileRow(FileItem file, int length, int depth) => new(
        file.OldPath is null ? file.Path[length..] : $"{file.OldPath} → {file.Path[length..]}", file.IsSubmodule ? "submodule" : "", depth, file.Status, file.IsMarked);

    private static string Summarize(IEnumerable<FileItem> files) => string.Join(", ", files.GroupBy(file => file.Status).OrderBy(group => group.Key)
        .Select(group => group.Key is { } status ? $"{group.Count()} {GetName(status)}" : group.Count() == 1 ? "1 file" : $"{group.Count()} files"));

    private static string GetName(FileChangeKind status) => status.ToString().ToLowerInvariant();

    private static Border CreateRow(FileRow row)
    {
        if (row.IsTitle) return new Border { Padding = new Thickness(12, 6, 12, 2), Child = new TextBlock { Text = row.Text, Foreground = PaleBrush, FontSize = 12 } };
        var text = new TextBlock { Text = DetailsView.Clean(row.Text), TextWrapping = TextWrapping.Wrap };
        var panel = new DockPanel();
        if (row.Folder is not null) AddLeft(row.IsExpanded ? "▾" : "▸", 14, PaleBrush);
        if (row.Status is { } status) AddLeft(GetName(status), 70, StatusBrushes[status]);
        if (row.Note.Length > 0)
        {
            var note = new TextBlock { Text = row.Note, Foreground = PaleBrush, FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            DockPanel.SetDock(note, Dock.Right);
            panel.Children.Add(note);
        }
        panel.Children.Add(text);
        var border = new Border { Padding = new Thickness(12 + row.Depth * 16, 2, 12, 2), Child = panel };
        border.Classes.Set(MarkedClass, row.IsMarked);
        return border;

        void AddLeft(string content, double width, IBrush brush)
        {
            var block = new TextBlock { Text = content, Width = width, Foreground = brush, FontSize = 12, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            DockPanel.SetDock(block, Dock.Left);
            panel.Children.Add(block);
        }
    }

}
