using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Displays the staged changes beside the files of the last commit.</summary>
public sealed class IndexView : UserControl
{
    /// <summary>Changed files are emphasized as long as the changed elements in the graph.</summary>
    private static readonly TimeSpan MarkDuration = TimeSpan.FromMilliseconds(2200);

    private static readonly IBrush PaleBrush = new SolidColorBrush(Color.Parse("#57606A"));
    private static readonly IBrush LineBrush = new SolidColorBrush(Color.Parse("#D0D7DE"));

    private readonly CheckBox _unchangedBox = new() { Content = "Unchanged files", FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 0, 0, 0), Margin = new Thickness(0, -6) };
    private readonly TextBlock _indexNote = CreateNote();
    private readonly TextBlock _commitNote = CreateNote();
    private readonly DispatcherTimer _timer = new() { Interval = MarkDuration };
    private readonly HashSet<string> _markedInIndex = [];
    private readonly HashSet<string> _markedInCommit = [];
    private GraphContent? _content;
    private bool _isUpdating;

    public IndexView()
    {
        _timer.Tick += (_, _) => StopMarking();
        _unchangedBox.IsCheckedChanged += (_, _) => { if (!_isUpdating) ShowUnchangedChanged?.Invoke(); };
        DockPanel.SetDock(_unchangedBox, Dock.Right);
        var index = CreateColumn("Index (staged)", _unchangedBox, _indexNote, IndexList);
        var commit = CreateColumn("Last commit (HEAD)", null, _commitNote, CommitList);
        commit.BorderBrush = LineBrush;
        commit.BorderThickness = new Thickness(1, 0, 0, 0);
        Grid.SetColumn(commit, 1);
        Content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Background = Brushes.White, Children = { index, commit } };
        Show(null);
    }

    /// <summary>Raised if the user changes <see cref="ShowUnchanged"/>.</summary>
    public event Action? ShowUnchangedChanged;

    public bool ShowUnchanged
    {
        get => _unchangedBox.IsChecked == true;
        set
        {
            _isUpdating = true;
            _unchangedBox.IsChecked = value;
            _isUpdating = false;
        }
    }

    internal FileListView IndexList { get; } = new("Files in the index");
    internal FileListView CommitList { get; } = new("Files of the last commit");
    internal string AllText => string.Join('\n', [_indexNote.Text, _commitNote.Text, .. IndexList.Rows.Concat(CommitList.Rows).Select(row => row.Text)]);
    internal Func<bool> PrefersReducedMotion { get; set; } = SystemOptions.PrefersReducedMotion;

    /// <param name="content">Null if no repository is displayed. The next content then belongs to another one.</param>
    public void Show(GraphContent? content)
    {
        var previous = _content;
        _content = content;
        if (content?.Files is not { } files)
        {
            StopMarking();
            _indexNote.Text = _commitNote.Text = "";
            IndexList.Show([], isOther: true);
            CommitList.Show([], isOther: true);
            return;
        }

        var state = content.State;
        UpdateCommitNote(state, files);
        if (previous is not null && ReferenceEquals(previous.Files, files) && previous.View.ShowUnchanged == content.View.ShowUnchanged) return;
        if (previous?.Files is { } old && !ReferenceEquals(old, files)) Mark(old, files, content.View);

        _indexNote.Text = state.IndexProblem is { } problem ? $"The index cannot be displayed. {problem}"
            : "New and changed files appear here only after git add."
                + (files.IsComplete ? "" : " Some files cannot be compared because objects are missing.");
        var changes = files.Changes.Select(change => new FileItem(change.Path, change.Kind, _markedInIndex.Contains(change.Path), change.OldPath)).ToList();
        List<FileSection> sections = [new(changes.Count == 0 && state.IndexProblem is null ? "Nothing staged" : null, changes)];
        if (content.View.ShowUnchanged && files.Unchanged.Length > 0) sections.Add(new FileSection("Same content as in the last commit", CreateItems(files.Unchanged, [])));
        IndexList.Show(sections, previous is null);
        CommitList.Show([new FileSection(null, CreateItems(files.Committed, _markedInCommit))], previous is null);
    }

    private static List<FileItem> CreateItems(IEnumerable<FileEntry> files, HashSet<string> marked) =>
        [.. files.Select(file => new FileItem(file.Path, null, marked.Contains(file.Path), null, file.IsSubmodule))];

    private void UpdateCommitNote(RepositoryState state, IndexContent files)
    {
        if (state.Head.Target is not { } id)
        {
            _commitNote.Text = "No commits yet.";
            return;
        }
        var count = files.Committed.Length == 1 ? "1 file" : $"{files.Committed.Length} files";
        _commitNote.Text = state.Commits.TryGetValue(id, out var commit)
            ? DetailsView.Clean($"{id.ToShortString()} {commit.Subject}  ({count}{(files.IsComplete ? "" : ", others are missing")})")
            : $"{id.ToShortString()} is missing.";
    }

    /// <summary>Emphasizes what was staged and what has arrived in the last commit.</summary>
    private void Mark(IndexContent old, IndexContent files, ViewOptions view)
    {
        StopMarking();
        if (view.Animation == AnimationSpeed.Off || PrefersReducedMotion()) return;
        _markedInIndex.UnionWith(files.Changes.Except(old.Changes).Select(change => change.Path));
        _markedInCommit.UnionWith(files.Committed.Except(old.Committed).Select(file => file.Path));
        if (_markedInIndex.Count + _markedInCommit.Count == 0) return;
        IndexList.IsMarking = CommitList.IsMarking = true;
        _timer.Start();
    }

    internal void StopMarking()
    {
        _timer.Stop();
        _markedInIndex.Clear();
        _markedInCommit.Clear();
        IndexList.IsMarking = CommitList.IsMarking = false;
    }

    private static TextBlock CreateNote() => new() { Foreground = PaleBrush, FontSize = 12, Margin = new Thickness(12, 0, 12, 4), TextWrapping = TextWrapping.Wrap };

    private static Border CreateColumn(string title, Control? option, TextBlock note, Control list)
    {
        var header = new DockPanel { Margin = new Thickness(12, 5, 12, 1) };
        if (option is not null) header.Children.Add(option);
        header.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(note, Dock.Top);
        return new Border { Child = new DockPanel { Children = { header, note, list } } };
    }
}
