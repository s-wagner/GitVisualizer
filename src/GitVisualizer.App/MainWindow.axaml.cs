using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Window of the prototype. It only connects the graph view with the opened repository.</summary>
public sealed partial class MainWindow : Window
{
    private RepositorySession? _session;
    private GraphContent? _content;
    private string? _message;

    public MainWindow()
    {
        InitializeComponent();
        OpenButton.Click += async (_, _) => await ChooseFolderAsync();
        FitButton.Click += (_, _) => Graph.FitToWindow();
        ResetButton.Click += (_, _) => Graph.ResetView();
        foreach (var box in new[] { ObjectsBox, IndexBox, DanglingBox }) box.IsCheckedChanged += (_, _) => ApplyOptions();
        Graph.CommitClicked += id => _session?.SelectCommitAsync(id);
        Graph.TreeClicked += id => _session?.ToggleTreeAsync(id);
        Closed += async (_, _) => await CloseSessionAsync();
    }

    private async Task ChooseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open Git repository" });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path) await OpenAsync(path);
    }

    /// <summary>Opens another repository. If this fails, the current one stays open.</summary>
    public async Task OpenAsync(string path)
    {
        RepositorySession session;
        try
        {
            session = await Task.Run(() => RepositorySession.Open(path));
        }
        catch (RepositoryException e)
        {
            _message = e.Message;
            UpdateStatus();
            return;
        }
        await CloseSessionAsync();
        _session = session;
        _message = null;
        Graph.Show(null);
        ObjectsBox.IsChecked = false;
        // Results of a repository that was closed in the meantime are ignored.
        session.ContentChanged += content => Dispatcher.UIThread.Post(() => { if (_session == session) Show(content); });
        session.MessageChanged += message => Dispatcher.UIThread.Post(() => { if (_session == session) { _message = message; UpdateStatus(); } });
        ApplyOptions();
        session.Start();
    }

    private async Task CloseSessionAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        _content = null;
        await session.DisposeAsync();
    }

    private void ApplyOptions() =>
        _session?.SetOptionsAsync(new ObjectOptions(ObjectsBox.IsChecked == true, IndexBox.IsChecked == true, DanglingBox.IsChecked == true));

    private void Show(GraphContent content)
    {
        _content = content;
        Graph.Show(content);
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var parts = new List<string>();
        if (_message is not null) parts.Add(_message);
        if (_session is not null && _content is { State: var state } content)
        {
            parts.Add(_session.RootDirectory);
            parts.Add(state.Commits.IsEmpty ? "No commits yet" : $"{state.Commits.Count} commits, {state.UnreachableCommits.Count} unreachable");
            if (content.History.HiddenCount > 0) parts.Add($"{content.History.HiddenCount} older commits are not displayed");
            if (state.Operations != RepositoryOperations.None) parts.Add($"In progress: {state.Operations}");
            parts.AddRange(state.Problems.Take(2));
        }
        StatusText.Text = string.Join("  |  ", parts);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.F5) _session?.Refresh();
    }
}
