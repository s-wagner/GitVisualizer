using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.App;

/// <summary>Connects graph view and details with the opened repository.</summary>
public sealed partial class MainWindow : Window
{
    private const double PresentationMagnification = 1.6;

    private readonly SettingsStore? _store;
    private AppSettings _settings;
    private RepositorySession? _session;
    private GraphContent? _content;
    private string? _openError;
    private string? _sessionError;
    private string? _settingsError;
    private bool _settingsFailed;
    private bool _isUpdatingOptions;
    private int _openCount;
    private string? _exportError;
    private bool _isPresenting;
    private double _detailsWidth;
    private readonly Dictionary<Control, double> _panelShares;

    public MainWindow() : this(null)
    {
    }

    /// <param name="store">Null if settings are neither loaded nor saved.</param>
    public MainWindow(SettingsStore? store)
    {
        InitializeComponent();
        _store = store;
        _settings = store?.Load() ?? new AppSettings();
        var layout = _settings.Window;
        (Width, Height, _detailsWidth) = (layout.Width, layout.Height, layout.DetailsWidth);
        ContentGrid.ColumnDefinitions[2].Width = new GridLength(_detailsWidth);
        if (layout.IsMaximized) WindowState = WindowState.Maximized;
        _panelShares = new Dictionary<Control, double> { [Files] = layout.FilesShare, [Events] = layout.EventsShare };
        Files.IsVisible = Events.IsVisible = Details.IsVisible = false;
        AnimationBox.ItemsSource = Enum.GetValues<AnimationSpeed>();
        ThemeBox.ItemsSource = Enum.GetValues<ColorTheme>();
        ScaleBox.ItemsSource = ViewOptions.Scales.Select(scale => $"{scale} %").ToList();
        ActualThemeVariantChanged += (_, _) => ApplyTheme();
        ApplyTheme();
        ShowOptions();

        OpenButton.Click += async (_, _) => await ChooseFolderAsync();
        PathBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(PathBox.Text)) return;
            e.Handled = true;
            await OpenAsync(PathBox.Text.Trim().Trim('"'));
        };
        RecentButton.Flyout!.Opened += (_, _) => ShowRecentRepositories();
        HeadButton.Click += (_, _) => GoToHead();
        FitButton.Click += (_, _) => Graph.FitToWindow();
        ResetButton.Click += (_, _) => Graph.ResetView();
        foreach (var box in new[] { ObjectsBox, IndexBox, DanglingBox, AllObjectsBox }) box.IsCheckedChanged += (_, _) => ApplyObjectOptions();
        foreach (var box in new[] { HorizontalBox, CollapseBox, UnreachableBox, BranchesBox, RemotesBox, TagsBox, OtherRefsBox, DetailsBox, FilesBox, EventsBox, ExplanationsBox, EmailBox, TopmostBox })
            box.IsCheckedChanged += (_, _) => ApplyViewOptions();
        Files.ShowUnchangedChanged += ApplyViewOptions;
        foreach (var box in new[] { AnimationBox, ThemeBox, ScaleBox }) box.SelectionChanged += (_, _) => ApplyViewOptions();
        ViewButton.Flyout!.Opened += (_, _) =>
        {
            AnimationNote.IsVisible = Graph.PrefersReducedMotion();
            ViewScroll.MaxHeight = Math.Max(200, Bounds.Height - 90);
        };
        ExportButton.Click += async (_, _) => await ExportAsync();
        PresentButton.Click += (_, _) => SetPresenting(true);
        EndPresentationButton.Click += (_, _) => SetPresenting(false);
        HelpButton.Click += (_, _) => ToggleHelp();
        Start.OpenRequested += async () => await ChooseFolderAsync();
        Start.CopyRequested += text => _ = CopyAsync(text);
        ContentGrid.SizeChanged += (_, e) => ContentGrid.ColumnDefinitions[2].MaxWidth = e.NewSize.Width / 2;
        Opened += (_, _) => FitToScreen();
        Closing += (_, _) => SaveLayout();

        Graph.Selected += selection =>
        {
            Help.Close();
            Select(selection);
        };
        Graph.SectionClicked += id => _session?.ExpandSectionAsync(id);
        Graph.ObjectToggled += id => _session?.ToggleObjectAsync(id);
        Details.PinToggled += id => _session?.TogglePinAsync(id);
        Graph.MenuRequested += ShowMenu;
        Details.LinkClicked += selection => FollowLink(selection);
        Details.TermClicked += term => ShowHelp(new TermPage(term));
        Files.HelpRequested += ShowHelp;
        Help.LinkClicked += selection => FollowLink(selection);
        Help.Closed += () =>
        {
            // Otherwise the first click on the same event would only remove the selection.
            Events.SelectedEvent = null;
            UpdateLayoutOptions();
        };
        Events.SelectedEventChanged += ShowEvent;
        Details.CopyRequested += text => _ = CopyAsync(text);
        CopyNoticeButton.Click += (_, _) => _ = CopyAsync(NoticeText.Text ?? "");
        DismissButton.Click += (_, _) =>
        {
            _openError = _settingsError = _sessionError = _exportError = null;
            UpdateStatus();
        };
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = GetDroppedPath(e) is null ? DragDropEffects.None : DragDropEffects.Link);
        AddHandler(DragDrop.DropEvent, async (_, e) => { if (GetDroppedPath(e) is { } path) await OpenAsync(path); });
        Closed += async (_, _) => await CloseSessionAsync();
    }

    private async Task ChooseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open Git repository" });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path) await OpenAsync(path);
    }

    private static string? GetDroppedPath(DragEventArgs e)
    {
        var path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        return File.Exists(path) ? Path.GetDirectoryName(path) : path;
    }

    /// <summary>Opens another repository. If this fails, the current one stays open.</summary>
    public async Task OpenAsync(string path)
    {
        var count = ++_openCount;
        RepositorySession session;
        try
        {
            var view = _settings.View;
            session = await Task.Run(() => RepositorySession.Open(path, view));
        }
        catch (RepositoryException e)
        {
            if (count != _openCount) return;
            _openError = e.Message;
            UpdateStatus();
            return;
        }
        // The user has already chosen another repository while this one was opened.
        if (count != _openCount)
        {
            await session.DisposeAsync();
            return;
        }

        var previous = CloseSessionAsync();
        _session = session;
        _openError = _sessionError = _exportError = null;
        PathBox.Text = session.RootDirectory;
        ToolTip.SetTip(PathBox, session.RootDirectory);
        Title = $"{Path.GetFileName(session.RootDirectory)} - GitVisualizer";
        ObjectsBox.IsChecked = false;
        Graph.Show(null);
        Details.Show(null, null);
        Files.Show(null);
        Events.Show([]);
        if (Help.Page is EventPage) Help.Close();
        ShowLastEvent([]);
        UpdateLayoutOptions();
        UpdateStatus();
        SaveSettings(_settings.WithRecent(session.RootDirectory));
        // Results of a repository that was closed in the meantime are ignored.
        session.ContentChanged += content => Dispatcher.UIThread.Post(() => { if (_session == session) Show(content); });
        session.MessageChanged += message => Dispatcher.UIThread.Post(() => { if (_session == session) { _sessionError = message; UpdateStatus(); } });
        _ = session.SetViewOptionsAsync(_settings.View);
        ApplyObjectOptions();
        session.Start();
        await previous;
    }

    private async Task CloseSessionAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        _content = null;
        await session.DisposeAsync();
    }

    private void Select(Selection? selection) => _session?.SelectAsync(selection);

    private async void FollowLink(Selection selection)
    {
        if (_session is not { } session) return;
        Help.Close();
        await session.SelectAsync(selection);
        // The content has been posted before, so it is already displayed when this is executed.
        Dispatcher.UIThread.Post(() =>
        {
            if (_session == session) Graph.BringSelectionIntoView();
        });
    }

    private void GoToHead()
    {
        if (_content is not { } content) return;
        if (content.State.Head.Target is not { } head) Graph.ResetView();
        else if (!Graph.Center(head)) Graph.ResetView();
    }

    private void ShowMenu(Selection selection)
    {
        if (_content is not { } content) return;
        var menu = new MenuFlyout();
        if (selection is RefSelection { Name: var name })
        {
            AddItem("Copy ref name", Ref.GetShortName(name));
            AddItem("Copy full ref name", name);
        }
        var commit = selection.GetCommit(content.State);
        if ((selection is ObjectItemSelection item ? item.Id : commit) is { } id)
        {
            AddItem("Copy hash", id.ToString());
            AddItem("Copy short hash", id.ToShortString());
        }
        if (content.ObjectView.ShowObjects && commit is { } pin && content.State.Commits.ContainsKey(pin))
            AddAction(DetailsView.GetPinText(content, pin), () => _session?.TogglePinAsync(pin));
        if (menu.Items.Count > 0) menu.ShowAt(Graph, showAtPointer: true);

        void AddItem(string header, string text) => AddAction(header, () => _ = CopyAsync(text));

        void AddAction(string header, Action action)
        {
            var menuItem = new MenuItem { Header = header, FontSize = FontSize * _settings.View.Scale / 100 };
            menuItem.Click += (_, _) => action();
            menu.Items.Add(menuItem);
        }
    }

    private async Task CopyAsync(string text)
    {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    private void ShowOptions()
    {
        _isUpdatingOptions = true;
        var view = _settings.View;
        HorizontalBox.IsChecked = view.IsHorizontal;
        CollapseBox.IsChecked = view.CollapseSections;
        UnreachableBox.IsChecked = view.ShowUnreachable;
        BranchesBox.IsChecked = !view.HiddenRefs.Contains(RefKind.Branch);
        RemotesBox.IsChecked = !view.HiddenRefs.Contains(RefKind.RemoteBranch);
        TagsBox.IsChecked = !view.HiddenRefs.Contains(RefKind.Tag);
        OtherRefsBox.IsChecked = !view.HiddenRefs.Contains(RefKind.Other);
        DetailsBox.IsChecked = view.ShowDetails;
        FilesBox.IsChecked = view.ShowIndex;
        Files.ShowUnchanged = view.ShowUnchanged;
        EventsBox.IsChecked = view.ShowEvents;
        AnimationBox.SelectedItem = view.Animation;
        ThemeBox.SelectedItem = view.Theme;
        ScaleBox.SelectedIndex = ViewOptions.Scales.IndexOf(view.Scale);
        ExplanationsBox.IsChecked = view.ShowExplanations;
        TopmostBox.IsChecked = view.IsTopmost;
        EmailBox.IsChecked = view.ShowEmail;
        _isUpdatingOptions = false;
        UpdateLayoutOptions();
    }

    private void ApplyViewOptions()
    {
        if (_isUpdatingOptions) return;
        (CheckBox Box, RefKind Kind)[] kinds = [(BranchesBox, RefKind.Branch), (RemotesBox, RefKind.RemoteBranch), (TagsBox, RefKind.Tag), (OtherRefsBox, RefKind.Other)];
        var view = new ViewOptions
        {
            IsHorizontal = HorizontalBox.IsChecked == true,
            CollapseSections = CollapseBox.IsChecked == true,
            ShowUnreachable = UnreachableBox.IsChecked == true,
            HiddenRefs = [.. kinds.Where(kind => kind.Box.IsChecked != true).Select(kind => kind.Kind)],
            ShowDetails = DetailsBox.IsChecked == true,
            ShowIndex = FilesBox.IsChecked == true,
            ShowUnchanged = Files.ShowUnchanged,
            ShowEvents = EventsBox.IsChecked == true,
            Animation = AnimationBox.SelectedItem is AnimationSpeed speed ? speed : _settings.View.Animation,
            Theme = ThemeBox.SelectedItem is ColorTheme theme ? theme : _settings.View.Theme,
            Scale = ScaleBox.SelectedIndex >= 0 ? ViewOptions.Scales[ScaleBox.SelectedIndex] : _settings.View.Scale,
            ShowExplanations = ExplanationsBox.IsChecked == true,
            IsTopmost = TopmostBox.IsChecked == true,
            ShowEmail = EmailBox.IsChecked == true
        };
        SaveSettings(_settings with { View = view });
        if (Help.Page is EventPage && !CanExplainEvents) Help.Close();
        UpdateLayoutOptions();
        _session?.SetViewOptionsAsync(view);
    }

    private void UpdateLayoutOptions()
    {
        var view = _settings.View;
        Topmost = view.IsTopmost;
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = view.Theme switch
            {
                ColorTheme.Light => ThemeVariant.Light,
                ColorTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
        var scale = view.Scale / 100.0;
        foreach (var host in new[] { ScaleHost, ViewHost, RecentHost }) host.LayoutTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
        Resources["ToolTipContentThemeFontSize"] = 12 * scale;

        Start.IsVisible = _session is null;
        Toolbar.IsVisible = StatusBar.IsVisible = !_isPresenting;
        PresentationBar.IsVisible = _isPresenting;
        var column = ContentGrid.ColumnDefinitions[2];
        if (column.Width.Value > 0) _detailsWidth = column.Width.Value;
        Details.IsVisible = view.ShowDetails && _session is not null && Help.Page is null && !_isPresenting;
        Help.IsVisible = Help.Page is not null && !_isPresenting;
        DetailsSplitter.IsVisible = Details.IsVisible || Help.IsVisible;
        column.Width = new GridLength(DetailsSplitter.IsVisible ? _detailsWidth : 0);
        ArrangeBottomPanels();
        UpdateObjectOptions();
    }

    private void UpdateObjectOptions()
    {
        IndexBox.IsEnabled = DanglingBox.IsEnabled = ObjectsBox.IsChecked == true;
        AllObjectsBox.IsEnabled = ObjectsBox.IsChecked == true && _content?.CanShowAllObjects == true;
    }

    /// <summary>
    /// Every splitter changes the rows above and below it, so there must not be an empty row between the visible panels.
    /// All heights are proportions, therefore the graph keeps its share in a small window.
    /// </summary>
    private void ArrangeBottomPanels()
    {
        // A bare repository has no index.
        var canShow = _session is not null && !_isPresenting;
        var showFiles = canShow && _settings.View.ShowIndex && _content is not { Files: null };
        (Control Panel, GridSplitter Splitter, bool IsVisible)[] panels = [(Files, FilesSplitter, showFiles), (Events, EventsSplitter, canShow && _settings.View.ShowEvents)];
        var rows = ContentGrid.RowDefinitions;
        ReadPanelShares();
        var total = rows[0].Height.Value;
        var next = 1;
        foreach (var (panel, splitter, isVisible) in panels)
        {
            panel.IsVisible = splitter.IsVisible = isVisible;
            if (!isVisible) continue;
            Grid.SetRow(splitter, next);
            Grid.SetRow(panel, next + 1);
            rows[next + 1].Height = new GridLength(_panelShares[panel] * total, GridUnitType.Star);
            next += 2;
        }
        for (; next < rows.Count; next += 2) rows[next + 1].Height = new GridLength(0);
    }

    /// <summary>The user changes the heights with the splitters.</summary>
    private void ReadPanelShares()
    {
        var rows = ContentGrid.RowDefinitions;
        // The graph can be reduced to nothing, but then there is no proportion that could be restored.
        if (rows[0].Height.Value < 1) return;
        foreach (var panel in _panelShares.Keys.Where(panel => panel.IsVisible).ToList())
            _panelShares[panel] = rows[Grid.GetRow(panel)].Height.Value / rows[0].Height.Value;
    }

    private void ApplyTheme()
    {
        Palette.SetTheme(ActualThemeVariant == ThemeVariant.Dark);
        Graph.InvalidateVisual();
    }

    /// <summary>The saved size can be larger than the screen that is used now.</summary>
    private void FitToScreen()
    {
        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } screen) return;
        Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
        Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling);
    }

    private void SaveLayout()
    {
        ReadPanelShares();
        var column = ContentGrid.ColumnDefinitions[2];
        var layout = _settings.Window with
        {
            IsMaximized = WindowState is WindowState.Maximized or WindowState.FullScreen,
            DetailsWidth = column.Width.Value > 0 ? column.Width.Value : _detailsWidth,
            FilesShare = _panelShares[Files],
            EventsShare = _panelShares[Events]
        };
        if (WindowState == WindowState.Normal) layout = layout with { Width = ClientSize.Width, Height = ClientSize.Height };
        SaveSettings(_settings with { Window = layout });
    }

    /// <summary>Shows only the graph and the last event, both larger.</summary>
    private void SetPresenting(bool isPresenting)
    {
        if (isPresenting == _isPresenting) return;
        _isPresenting = isPresenting;
        Graph.SetMagnification(isPresenting ? PresentationMagnification : 1);
        UpdateLayoutOptions();
        Graph.Focus();
    }

    private void ShowLastEvent(ImmutableArray<RepositoryEvent> events) =>
        LastEventText.Text = events.IsEmpty ? "Run a Git command in this repository and its effect appears here." : DetailsView.Clean(events[0].Text);

    private void ToggleHelp()
    {
        if (Help.Page is not (null or EventPage) && !_isPresenting) Help.Close();
        else ShowHelp(new OverviewPage());
    }

    private void ShowHelp(HelpPage page)
    {
        SetPresenting(false);
        Help.Show(page);
        UpdateLayoutOptions();
    }

    private bool CanExplainEvents => _settings.View is { ShowExplanations: true, ShowDetails: true };

    private void ShowEvent(RepositoryEvent? item)
    {
        Graph.Highlight(item);
        if (item is not null && _content is { } content && CanExplainEvents)
        {
            Help.ShowEvent(item, content.State);
            UpdateLayoutOptions();
        }
        else if (Help.Page is EventPage)
        {
            Help.Close();
        }
    }

    private async Task ExportAsync()
    {
        if (_session is not { } session || _content is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export the visible part of the graph",
            SuggestedFileName = Path.GetFileName(session.RootDirectory),
            DefaultExtension = "png",
            FileTypeChoices =
            [
                new FilePickerFileType("PNG picture") { Patterns = ["*.png"], MimeTypes = ["image/png"], AppleUniformTypeIdentifiers = ["public.png"] },
                new FilePickerFileType("SVG picture") { Patterns = ["*.svg"], MimeTypes = ["image/svg+xml"], AppleUniformTypeIdentifiers = ["public.svg-image"] }
            ]
        });
        if (file is not null) await ExportAsync(file.TryGetLocalPath());
    }

    /// <param name="path">Null if the user has chosen a location that is not a normal file.</param>
    internal async Task ExportAsync(string? path)
    {
        if (_session is not { } session) return;
        _exportError = path is null ? "The picture can only be saved in a local folder." : await GraphExport.SaveAsync(Graph, path, session.Directories);
        UpdateStatus();
    }

    private void ApplyObjectOptions()
    {
        UpdateObjectOptions();
        _session?.SetObjectOptionsAsync(new ObjectOptions(
            ObjectsBox.IsChecked == true, IndexBox.IsChecked == true, DanglingBox.IsChecked == true, AllObjectsBox.IsChecked == true));
    }

    private void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        if (_store is null || _store.Save(settings) is not { } reason || _settingsFailed) return;
        // One message is sufficient, everything else works without saved settings.
        _settingsFailed = true;
        _settingsError = $"The settings cannot be saved: {reason}";
        UpdateStatus();
    }

    private void ShowRecentRepositories()
    {
        RecentPanel.Children.Clear();
        if (_settings.RecentRepositories.IsEmpty) RecentPanel.Children.Add(new TextBlock { Text = "No repository was opened yet.", Margin = new Thickness(8) });
        var entries = new Dictionary<string, TextBlock>();
        foreach (var path in _settings.RecentRepositories)
        {
            var note = new TextBlock { Text = "not found", FontSize = 12, FontStyle = FontStyle.Italic, IsVisible = false };
            entries.Add(path, note);
            var open = new Button
            {
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = Path.GetFileName(path), FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = path, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                        note
                    }
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent
            };
            open.Click += async (_, _) =>
            {
                RecentButton.Flyout!.Hide();
                await OpenAsync(path);
            };
            var remove = new Button { Content = "✕", Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, [ToolTip.TipProperty] = "Remove from this list" };
            remove.Click += (_, _) =>
            {
                SaveSettings(_settings.WithoutRecent(path));
                ShowRecentRepositories();
            };
            DockPanel.SetDock(remove, Dock.Right);
            RecentPanel.Children.Add(new DockPanel { Children = { remove, open } });
        }
        // Network drives can be slow, so the list is displayed before.
        _ = MarkMissingRepositoriesAsync(entries);
    }

    private static async Task MarkMissingRepositoriesAsync(Dictionary<string, TextBlock> entries)
    {
        foreach (var (path, note) in entries)
            note.IsVisible = !await Task.Run(() => GitRepositoryReader.IsRepository(path));
    }

    private void Show(GraphContent content)
    {
        _content = content;
        ArrangeBottomPanels();
        UpdateObjectOptions();
        Graph.Show(content);
        Details.Show(content, _session);
        Files.Show(content);
        Events.Show(content.Events);
        ShowLastEvent(content.Events);
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var notices = new[] { _openError, _sessionError, _settingsError, _exportError }.OfType<string>().ToList();
        NoticeText.Text = string.Join("\n", notices);
        NoticeBar.IsVisible = notices.Count > 0;

        if (_session is not { } session) return;
        StatusText.Text = _content is null ? "Loading..." : string.Join("  |  ", GetStatus(session, _content));
    }

    private static IEnumerable<string> GetStatus(RepositorySession session, GraphContent content)
    {
        var state = content.State;
        var commits = state.Commits.Count == 1 ? "1 commit" : $"{state.Commits.Count} commits";
        if (!state.IsComplete) yield return $"{(state.Commits.IsEmpty ? "No reachable commits" : commits)}, searching for unreachable commits...";
        else yield return state.Commits.IsEmpty ? "No commits yet" : $"{commits}, {state.UnreachableCommits.Count} unreachable";
        if (content.History.HiddenCount > 0) yield return $"{content.History.HiddenCount} older commits are not displayed";
        foreach (var (operation, name) in OperationNames)
            if (state.Operations.HasFlag(operation)) yield return $"{name} in progress";
        if (state.ShallowCommits.Count > 0) yield return "Shallow clone";

        var others = state.Refs.Where(r => r.Target is not null && (r.Peeled is not { } id || !state.Commits.ContainsKey(id))).ToList();
        if (others.Count > 0)
            yield return $"Refs not displayed because they do not point to an existing commit: {string.Join(", ", others.Take(3).Select(r => r.ShortName))}{(others.Count > 3 ? ", ..." : "")}";
        if (!session.ReceivesEvents) yield return "Changes are only checked every 5 seconds";
        foreach (var problem in state.Problems.Take(2)) yield return problem;
        if (state.Problems.Length > 2) yield return $"{state.Problems.Length - 2} more problems";
    }

    private static readonly ImmutableArray<(RepositoryOperations Operation, string Name)> OperationNames =
    [
        (RepositoryOperations.Merge, "Merge"), (RepositoryOperations.Rebase, "Rebase"), (RepositoryOperations.CherryPick, "Cherry-pick"),
        (RepositoryOperations.Revert, "Revert"), (RepositoryOperations.ApplyMailbox, "Applying patches"), (RepositoryOperations.Bisect, "Bisect")
    ];

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        switch (e.Key)
        {
            case Key.F1: ToggleHelp(); break;
            case Key.F5: _session?.Refresh(); break;
            case Key.F9: ObjectsBox.IsChecked = ObjectsBox.IsChecked != true; break;
            case Key.F11: SetPresenting(!_isPresenting); break;
            case Key.Escape when _isPresenting: SetPresenting(false); break;
            case Key.Escape when Help.Page is not null: Help.Close(); break;
            case Key.Escape: Select(null); break;
            case Key.O when e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta: _ = ChooseFolderAsync(); break;
            case Key.Home: GoToHead(); break;
            default: return;
        }
        e.Handled = true;
    }
}
