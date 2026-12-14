using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

internal abstract record HelpPage;
internal sealed record OverviewPage : HelpPage;
internal sealed record LegendPage : HelpPage;
internal sealed record GlossaryPage : HelpPage;

/// <param name="Term">Name of an entry in the glossary.</param>
internal sealed record TermPage(string Term) : HelpPage;

internal sealed record IndexPage : HelpPage;
internal sealed record LastCommitPage : HelpPage;
internal sealed record EventPage(RepositoryEvent Event) : HelpPage;

/// <summary>Displays legend, glossary and explanations in place of the details.</summary>
public sealed class HelpView : UserControl
{
    private const int MaxLinks = 10;

    private static readonly (string Keys, string Effect)[] Shortcuts =
    [
        ("F1", "Show or close this help"), ("F5", "Read the repository again"), ("F9", "Show or hide the objects"), ("F11", "Start or end the presentation mode"),
        ("Ctrl+O", "Open a repository"), ("Home", "Go to HEAD"), ("Ctrl+wheel, + −", "Zoom the graph"), ("0", "Original size"),
        ("Arrow keys", "Select the next commit along the history or another ref of the same commit. Behind the last ref they lead to the objects."),
        ("Enter", "Expand or collapse a folder or a tree"), ("Esc", "End the presentation mode, close the help or remove the selection")
    ];

    private readonly StackPanel _panel = new() { Margin = new Thickness(14, 4, 14, 14), Spacing = 10 };
    private readonly ScrollViewer _scroll;
    private readonly Button _back = CreateButton("← Back");
    private readonly Stack<HelpPage> _history = [];
    private RepositoryState? _state;

    public HelpView()
    {
        var close = CreateButton("Close");
        close.Click += (_, _) => Close();
        _back.Click += (_, _) => { if (_history.TryPop(out var page)) Display(page); };
        DockPanel.SetDock(close, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(10, 8, 10, 4), LastChildFill = false, Children = { close, _back } };
        DockPanel.SetDock(header, Dock.Top);
        _scroll = new ScrollViewer { Content = _panel };
        Content = new DockPanel { Background = Palette.Background, Children = { header, _scroll } };
        IsVisible = false;
    }

    /// <summary>Raised if the user follows a link to an element of the graph.</summary>
    public event Action<Selection>? LinkClicked;

    public event Action? Closed;

    internal HelpPage? Page { get; private set; }

    /// <summary>All visible texts, one per line.</summary>
    internal string AllText => string.Join('\n', VisualTexts.Get(_panel));

    internal void Show(HelpPage page)
    {
        if (Page is { } previous && previous != page) _history.Push(previous);
        Display(page);
    }

    /// <param name="state">Needed to know which of the affected elements still exist.</param>
    internal void ShowEvent(RepositoryEvent item, RepositoryState state)
    {
        _history.Clear();
        _state = state;
        Display(new EventPage(item));
    }

    public void Close()
    {
        if (Page is null) return;
        (Page, _state) = (null, null);
        _history.Clear();
        IsVisible = false;
        Closed?.Invoke();
    }

    private void Display(HelpPage page)
    {
        Page = page;
        IsVisible = true;
        _back.IsVisible = _history.Count > 0;
        _panel.Children.Clear();
        switch (page)
        {
            case OverviewPage: AddOverview(); break;
            case LegendPage: AddTitle("Legend"); _panel.Children.Add(new LegendView()); break;
            case GlossaryPage: AddGlossary(); break;
            case TermPage { Term: var term }: AddTerm(term); break;
            case IndexPage: AddTitle("Index"); AddText(Explanations.Index); break;
            case LastCommitPage: AddTitle("Last commit"); AddText(Explanations.LastCommit); break;
            case EventPage { Event: var item }: AddEvent(item); break;
        }
        _scroll.Offset = default;
    }

    private void AddOverview()
    {
        AddTitle("Help");
        AddText("GitVisualizer shows what happens inside a [repository] while you work with Git in a terminal or another program. It only reads and never changes anything.");
        AddLink("Legend: shapes, lines and colors", new LegendPage());
        AddLink("Glossary: terms of Git", new GlossaryPage());
        AddLink("Index: from the file to the commit", new IndexPage());
        AddCaption("Keys");
        foreach (var (keys, effect) in Shortcuts)
        {
            var text = new TextBlock { Text = effect, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            _panel.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("110,*"),
                Children = { new TextBlock { Text = keys, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, text }
            });
        }
        AddCaption("About");
        _panel.Children.Add(new SelectableTextBlock
        {
            Text = $"GitVisualizer {typeof(HelpView).Assembly.GetName().Version!.ToString(3)}\nFree software under the MIT license", TextWrapping = TextWrapping.Wrap
        });
    }

    private void AddGlossary()
    {
        AddTitle("Glossary");
        foreach (var term in Explanations.Glossary.Keys) AddLink(term, new TermPage(term));
    }

    private void AddTerm(string term)
    {
        AddTitle(Explanations.Glossary.Keys.First(key => key.Equals(term, StringComparison.OrdinalIgnoreCase)));
        AddText(Explanations.Glossary[term]);
        AddLink("All terms", new GlossaryPage());
    }

    private void AddEvent(RepositoryEvent item)
    {
        AddTitle("Event");
        _panel.Children.Add(new TextBlock { Text = item.When.ToString("HH:mm:ss", CultureInfo.InvariantCulture), Foreground = Palette.PaleText, FontSize = 12 });
        _panel.Children.Add(new SelectableTextBlock { Text = DetailsView.Clean(item.Text), TextWrapping = TextWrapping.Wrap });
        AddCaption("What does this mean?");
        AddText(Explanations.Explain(item.Kind));

        var state = _state!;
        var refs = item.Refs.Select(name =>
            name == "HEAD" ? (Name: name, Target: (Selection)new HeadSelection(null)) : (Ref.GetShortName(name), new RefSelection(name)));
        var commits = item.Commits.Select(id => (Name: $"{id.ToShortString()} {state.Commits.GetValueOrDefault(id)?.Subject}", Target: (Selection)new CommitSelection(id)));
        var links = refs.Concat(commits).Where(link => link.Target.IsValid(state)).ToList();
        if (links.Count == 0) return;
        AddCaption("Affected");
        foreach (var (name, target) in links.Take(MaxLinks))
        {
            var link = RichText.CreateLink(DetailsView.Clean(name));
            link.Click += (_, _) => LinkClicked?.Invoke(target);
            _panel.Children.Add(link);
        }
        if (links.Count > MaxLinks) _panel.Children.Add(new TextBlock { Text = $"{links.Count - MaxLinks} more", Foreground = Palette.PaleText });
    }

    private void AddTitle(string text) => _panel.Children.Add(new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });

    private void AddCaption(string text) => _panel.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });

    private void AddText(string text)
    {
        foreach (var paragraph in text.Split('\n')) _panel.Children.Add(new RichText(paragraph, term => Show(new TermPage(term))));
    }

    private void AddLink(string text, HelpPage page)
    {
        var link = RichText.CreateLink(text);
        link.Click += (_, _) => Show(page);
        _panel.Children.Add(link);
    }

    private static Button CreateButton(string text) => new() { Content = text, FontSize = 12, Padding = new Thickness(8, 2) };
}
