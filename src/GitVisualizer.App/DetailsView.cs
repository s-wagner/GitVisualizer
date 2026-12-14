using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Displays the details of the selected commit, ref or object.</summary>
public sealed class DetailsView : UserControl
{
    private const int MaxFiles = 500;
    private const int MaxSources = 10;
    private const int MaxCachedChanges = 100;
    private const int MaxMessageLength = 20_000;

    private static readonly FontFamily HashFont = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private readonly StackPanel _panel = new() { Margin = new Thickness(14, 10), Spacing = 10 };
    private readonly ScrollViewer _scroll;

    // Commits never change, so the result remains valid.
    private readonly Dictionary<ObjectId, TreeChanges> _changes = [];
    private readonly Dictionary<ObjectId, TagObject> _tags = [];
    private (ObjectId Id, ObjectContent Content)? _object;
    private GraphContent? _content;
    private RepositorySession? _session;

    public DetailsView()
    {
        Content = _scroll = new ScrollViewer { Content = _panel };
        Show(null, null);
    }

    /// <summary>Raised if the user follows a link to another element.</summary>
    public event Action<Selection>? LinkClicked;

    /// <summary>Raised with a term of the glossary.</summary>
    public event Action<string>? TermClicked;

    public event Action<string>? CopyRequested;

    /// <summary>Raised with a commit whose objects should stay visible or not.</summary>
    public event Action<ObjectId>? PinToggled;

    internal static string GetPinText(GraphContent content, ObjectId id) => content.PinnedCommits.Contains(id) ? "Unpin objects" : "Pin objects";

    public void Show(GraphContent? content, RepositorySession? session)
    {
        var offset = content?.Selection == _content?.Selection ? _scroll.Offset : default;
        if (session != _session)
        {
            _changes.Clear();
            _tags.Clear();
            _object = null;
        }
        _content = content;
        _session = session;
        _panel.Children.Clear();
        switch (content?.Selection)
        {
            case CommitSelection { Id: var id }: AddCommit(content.State.Commits[id]); break;
            case RefSelection selection: AddRef(selection.Find(content.State)!); break;
            case HeadSelection selection: AddHead(selection, selection.Find(content.State)!); break;
            case ObjectViewSelection selection: AddObject(content.Objects.Nodes.First(selection.Matches)); break;
            default: Add(CreateText(content is null ? "No repository is open." : "Select a commit, a ref or an event to see its details.", isPale: true)); break;
        }
        _scroll.Offset = offset;
    }

    /// <summary>All visible texts, one per line.</summary>
    internal string AllText => string.Join('\n', VisualTexts.Get(_panel));

    /// <summary>Follows the first link with the given text.</summary>
    internal void FollowLink(string text) =>
        LinkClicked?.Invoke((Selection)VisualTexts.GetControls(_panel).OfType<Button>().First(button => button.Tag is Selection && VisualTexts.Get(button).Contains(text)).Tag!);

    /// <summary>Explains the selected element directly below its title.</summary>
    private void AddExplanation(string text)
    {
        if (!_content!.View.ShowExplanations) return;
        var panel = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = "What is this?", FontWeight = FontWeight.SemiBold } } };
        foreach (var paragraph in text.Split('\n')) panel.Children.Add(new RichText(paragraph, term => TermClicked?.Invoke(term)));
        Add(new Border
        {
            Background = Palette.Panel, BorderBrush = Palette.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8), Child = panel
        });
    }

    private void AddCommit(Commit commit)
    {
        var state = _content!.State;
        var stash = state.Stashes.IndexOf(commit.Id);
        AddTitle(stash >= 0 ? $"Stash entry {stash}" : $"Commit {commit.Id.ToShortString()}");
        if (state.UnreachableCommits.Contains(commit.Id))
            Add(CreateText("Unreachable: no ref leads to this commit any more. It exists until Git removes it.", isPale: true));
        AddExplanation(Explanations.Explain(commit, state));
        if (_content.LostCommit is { } lost) AddLostCommit(lost);
        AddHash("Hash", commit.Id);
        if (_content.Objects.Edges.Any(edge => edge.Commit?.Commit.Id == commit.Id)) AddField("Tree", CreateLink($"tree {commit.Tree.ToShortString()}", new ObjectItemSelection(commit.Tree)));
        AddPin(commit.Id);

        var message = commit.Message.TrimEnd();
        if (message.Length > MaxMessageLength) message = message[..MaxMessageLength] + "…";
        AddField("Message", CreateText(message.Length == 0 ? "(no message)" : message));
        AddField("Author", CreateText(Format(commit.Author)));
        AddField("Committer", CreateText(Format(commit.Committer)));

        if (commit.Parents.IsEmpty) AddField("Parents", CreateText("None, this is a root commit."));
        else AddField(commit.Parents.Length == 1 ? "Parent" : "Parents", [.. commit.Parents.Select((id, i) => CreateCommitLink(id, GetParentNote(commit, i)))]);

        var refs = state.Refs.Where(r => r.Peeled == commit.Id && r.Kind != RefKind.Stash).ToList();
        var links = refs.Select(r => CreateLink(Describe(r), new RefSelection(r.Name))).ToList();
        if (state.Head.Target == commit.Id) links.Insert(0, CreateLink("HEAD", new HeadSelection(null)));
        links.AddRange(state.OtherWorktrees.Where(other => other.Head.Target == commit.Id)
            .Select(other => CreateLink($"HEAD of worktree {other.Worktree}", new HeadSelection(other.Worktree))));
        if (links.Count > 0) AddField("Refs", [.. links]);

        AddChangedFiles(commit);
    }

    private void AddLostCommit(LostCommit lost)
    {
        var note = CreateText(lost.IsKept
            ? "The reflog still leads to this commit, so Git keeps it for now."
            : "The reflog does not lead to this commit. Git can remove it at any time.", isPale: true);
        if (lost.Cause is not { } cause)
        {
            AddField("Reflog", CreateText("It does not contain the reason why this commit became unreachable."), note);
            return;
        }
        var target = cause.New is { } id ? $"moved from {cause.Old!.Value.ToShortString()} to {id.ToShortString()}" : "was deleted";
        var isHead = cause.RefName.EndsWith("HEAD", StringComparison.Ordinal);
        var name = isHead ? cause.RefName : $"{(cause.RefName.StartsWith("refs/heads/", StringComparison.Ordinal) ? "Branch " : "")}{Ref.GetShortName(cause.RefName)}";
        AddField("Became unreachable", CreateText($"{name} {target}\n{FormatTime(cause.When)}"));
        AddField("Reason in the reflog", CreateText(cause.Message.Length == 0 ? "(none)" : cause.Message), note);
        // HEAD only left the commit, but the branch still contained it. Deleting a branch also deletes its reflog.
        if (isHead && GetLeftBranch(cause.Message) is { } branch && _content!.State.Refs.All(r => r.Name != "refs/heads/" + branch))
            Add(CreateText($"The branch {branch} does not exist any more. Its own reflog was deleted with it.", isPale: true));
    }

    /// <summary>Format of the message: checkout: moving from feature to main</summary>
    private static string? GetLeftBranch(string message)
    {
        const string prefix = "checkout: moving from ";
        if (!message.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = message[prefix.Length..].Split(' ')[0];
        return ObjectId.TryParse(name, out _) ? null : name;
    }

    private static string FormatTime(DateTimeOffset time) => time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);

    private string GetParentNote(Commit commit, int index)
    {
        if (!_content!.State.Commits.ContainsKey(commit.Parents[index]))
            return _content.State.ShallowCommits.Contains(commit.Id) ? "not in this shallow clone" : "missing";
        if (_content.State.Stashes.Contains(commit.Id)) return index switch { 0 => "base", 1 => "staged changes", _ => "untracked files" };
        return commit.Parents.Length > 1 && index == 0 ? "first parent" : "";
    }

    private static string Describe(Ref r) => r.Kind switch
    {
        RefKind.Branch => $"Branch {r.ShortName}",
        RefKind.RemoteBranch => $"Remote-tracking branch {r.ShortName}",
        RefKind.Tag => $"{(r.IsAnnotatedTag ? "Annotated" : "Lightweight")} tag {r.ShortName}",
        _ => r.Name
    };

    private string Format(Signature signature)
    {
        var email = _content!.View.ShowEmail && signature.Email.Length > 0 ? $" <{signature.Email}>" : "";
        return $"{signature.Name}{email}\n{FormatTime(signature.When)}";
    }

    private async void AddChangedFiles(Commit commit)
    {
        var caption = commit.Parents.IsEmpty ? "Changed files" : "Changed files compared to the first parent";
        if (_changes.TryGetValue(commit.Id, out var known))
        {
            AddField(caption, CreateFileList(known));
            return;
        }

        var placeholder = new ContentControl { Content = CreateText("Loading…", isPale: true) };
        AddField(caption, placeholder);
        var session = _session!;
        var changes = await session.ReadChangesAsync(_content!.State, commit);
        // The placeholder is not visible any more if something else was selected in the meantime.
        placeholder.Content = changes is null ? CreateText("Not available because the parent is missing.", isPale: true) : CreateFileList(changes);
        if (changes is not { IsComplete: true } || session != _session) return;
        if (_changes.Count >= MaxCachedChanges) _changes.Clear();
        _changes[commit.Id] = changes;
    }

    private static StackPanel CreateFileList(TreeChanges changes)
    {
        var panel = new StackPanel { Spacing = 2 };
        foreach (var file in changes.Files.Take(MaxFiles))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("68,*") };
            row.Children.Add(new TextBlock { Text = file.Kind.ToString().ToLowerInvariant(), Foreground = Palette.PaleText, FontSize = 12 });
            var name = CreateText(Clean(file.OldPath is null ? file.Path : $"{file.OldPath} → {file.Path}"));
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            panel.Children.Add(row);
        }
        if (changes.Files.Length > MaxFiles) panel.Children.Add(CreateText($"{changes.Files.Length - MaxFiles} more files", isPale: true));
        if (changes.Files.IsEmpty && changes.IsComplete) panel.Children.Add(CreateText("None", isPale: true));
        if (!changes.IsComplete) panel.Children.Add(CreateText("The list is incomplete because objects are missing or there are too many files.", isPale: true));
        return panel;
    }

    private void AddPin(ObjectId id)
    {
        if (_content is not { ObjectView.ShowObjects: true } content) return;
        var button = new Button { Content = GetPinText(content, id), FontSize = 12, Padding = new Thickness(8, 2) };
        button.Click += (_, _) => PinToggled?.Invoke(id);
        var isPinned = content.PinnedCommits.Contains(id);
        var note = isPinned && content.PinnedCommits.Length == 2 ? "Two commits are pinned, so their objects are compared: new, old or in both."
            : isPinned ? "The objects of this commit stay visible. Pin exactly one other commit to compare them."
            : "Keeps the objects of this commit visible if you select something else.";
        AddField("Objects", button, CreateText(note, isPale: true));
    }

    private void AddObject(ObjectNode node)
    {
        var (content, state) = (_content!, _content!.State);
        if (node.Id is not { } id)
        {
            AddTitle("Index");
            AddExplanation(Explanations.IndexObject);
            if (content.Files is { } files)
                AddField("Files", CreateText($"{files.Changes.Length} staged, {files.Unchanged.Length} with the same content as in the last commit"));
            return;
        }
        AddTitle(node.Kind == ObjectNodeKind.Submodule ? $"Commit {id.ToShortString()} of a submodule" : $"{node.Kind} {id.ToShortString()}");
        if (node.IsDangling) Add(CreateText("Unreachable: no commit, tag or staged file leads to this object any more. It exists until Git removes it.", isPale: true));
        var names = content.Objects.Edges.Where(edge => edge.Target == node && edge.Name.Length > 0).ToList();
        AddExplanation(Explanations.Explain(node, names.Select(edge => edge.Name).Distinct().Count()));
        AddHash("Hash", id);
        if (node.Use != ObjectUse.Unknown)
        {
            AddField("Pinned commits", CreateText(node.Use switch
            {
                ObjectUse.Both => "Both use this object.", ObjectUse.OnlyNewer => "Only the newer one uses this object.", _ => "Only the older one uses this object."
            }));
        }

        var sources = new List<Control>();
        sources.AddRange(content.Objects.Edges.Where(edge => edge.Target == node && edge.Commit is not null).Select(edge => CreateCommitLink(edge.Commit!.Commit.Id, "its root tree")));
        sources.AddRange(names.Take(MaxSources).Select(edge => CreateLink(
            $"{edge.Name} in {(edge.Source!.Id is { } source ? $"tree {source.ToShortString()}" : "the index")}", ObjectViewSelection.Create(edge.Source))));
        if (names.Count > MaxSources) sources.Add(CreateText($"{names.Count - MaxSources} more", isPale: true));
        // Other commits can use the same object, but nobody knows which ones without searching everything.
        if (sources.Count > 0) AddField("Displayed references to this object", [.. sources]);
        if (content.Objects.Tags.FirstOrDefault(tag => tag.Tag == node) is { } target)
            AddField("Refers to", CreateCommitLink(target.Commit.Commit.Id, ""));
        if (node.Kind != ObjectNodeKind.Submodule) AddContent(id);
    }

    private async void AddContent(ObjectId id)
    {
        var panel = new StackPanel { Spacing = 10 };
        Add(panel);
        if (_object is not var (known, content) || known != id)
        {
            var session = _session!;
            var read = await session.ReadContentAsync(id);
            if (session != _session) return;
            if (read is null)
            {
                panel.Children.Add(CreateText("The content cannot be read. The object is missing or damaged.", isPale: true));
                return;
            }
            _object = (id, content = read);
        }
        panel.Children.Add(CreateField("Size", CreateText(content.Size == 1 ? "1 byte" : $"{content.Size.ToString("N0", CultureInfo.InvariantCulture)} bytes")));
        panel.Children.Add(CreateField("Content", content switch
        {
            { Kind: ContentKind.TooLarge } => CreateText("This object is too large to be displayed.", isPale: true),
            { Text: null } => CreateText("Binary data, which cannot be displayed as text.", isPale: true),
            { Text.Length: 0 } => CreateText("Empty", isPale: true),
            // The last line break would look like an empty line.
            _ => CreateContent(content.Text.EndsWith('\n') ? content.Text[..^1] : content.Text)
        }));
        if (content.Kind == ContentKind.Utf16Text) panel.Children.Add(CreateText("Encoded as UTF-16. Git treats such files as binary data.", isPale: true));
        if (content.IsShortened) panel.Children.Add(CreateText("Only the beginning is displayed.", isPale: true));
    }

    private static Border CreateContent(string text) => new()
    {
        Background = Palette.Panel, BorderBrush = Palette.Border, BorderThickness = new Thickness(1), Padding = new Thickness(8, 6),
        Child = new SelectableTextBlock { Text = Clean(text), FontFamily = HashFont, FontSize = 12, TextWrapping = TextWrapping.Wrap }
    };

    private void AddRef(Ref r)
    {
        AddTitle(Describe(r));
        AddExplanation(Explanations.Explain(r, _content!.State));
        AddField("Full name", CreateText(r.Name), CreateCopyButton("Copy name", r.ShortName));
        if (r.SymbolicTarget is { } name)
            AddField("Points to the ref", _content!.State.Refs.Any(other => other.Name == name) ? CreateLink(name, new RefSelection(name)) : CreateText(name));
        if (r.Kind == RefKind.RemoteBranch)
            Add(CreateText("This is the last known state of the remote, not its current state. Git updates it with fetch, pull and push.", isPale: true));
        if (r.Target is null) AddField("Target", CreateText("Does not exist"));
        else if (r.Peeled is null) AddHash("Target", r.Target.Value);
        else AddField(r.IsAnnotatedTag ? "Tagged commit" : "Target", CreateCommitLink(r.Peeled.Value, ""));

        if (_content!.Tracking.TryGetValue(r.Name, out var tracking)) AddUpstream(tracking);
        else if (r.Kind == RefKind.Branch) AddField("Upstream", CreateText("None"));
        if (r.IsAnnotatedTag && r.Target is { } tag) AddTag(tag);
    }

    private void AddUpstream(Tracking tracking)
    {
        var name = Ref.GetShortName(tracking.Upstream);
        if (!tracking.Exists)
        {
            AddField("Upstream", CreateText(name), CreateText("This ref does not exist. It was deleted or never fetched.", isPale: true));
            return;
        }
        var distance = (tracking.Ahead, tracking.Behind) switch
        {
            (0, 0) => "Both point to the same commit.",
            (_, 0) => $"{Count(tracking.Ahead)} ahead.",
            (0, _) => $"{Count(tracking.Behind)} behind.",
            _ => $"{Count(tracking.Ahead)} ahead and {Count(tracking.Behind)} behind."
        };
        var isRemote = tracking.Upstream.StartsWith("refs/remotes/", StringComparison.Ordinal);
        AddField("Upstream", CreateLink(name, new RefSelection(tracking.Upstream)),
            CreateText(distance + (isRemote ? $" This refers to the last known state of the remote." : "")));

        static string Count(int number) => number == 1 ? "1 commit" : $"{number} commits";
    }

    private async void AddTag(ObjectId id)
    {
        var panel = new StackPanel { Spacing = 10 };
        Add(panel);
        if (!_tags.TryGetValue(id, out var tag))
        {
            var session = _session!;
            tag = await session.ReadTagAsync(id);
            if (tag is null || session != _session) return;
            _tags[id] = tag;
        }
        panel.Children.Add(CreateField("Tag message", CreateText(tag.Message.TrimEnd())));
        if (tag.Tagger is { } tagger) panel.Children.Add(CreateField("Tagger", CreateText(Format(tagger))));
        panel.Children.Add(CreateField("Tag object", CreateHash(id), CreateCopyButton("Copy hash", id.ToString())));
    }

    private void AddHead(HeadSelection selection, Head head)
    {
        AddTitle(selection.Worktree is null ? "HEAD" : $"HEAD of worktree {selection.Worktree}");
        AddExplanation(Explanations.Explain(selection, head));
        if (selection.Worktree is not null) Add(CreateText("Every worktree of a repository has its own HEAD.", isPale: true));
        if (head.Branch is { } branch)
        {
            var exists = _content!.State.Refs.Any(r => r.Name == branch);
            AddField("Points to the branch", exists ? CreateLink(Ref.GetShortName(branch), new RefSelection(branch)) : CreateText(Ref.GetShortName(branch)));
            if (head.Target is null) Add(CreateText("This branch does not exist yet. The next commit creates it.", isPale: true));
        }
        else
        {
            Add(CreateText("HEAD points directly to a commit and not to a branch (detached HEAD).", isPale: true));
        }
        if (head.Target is { } target) AddField("Current commit", CreateCommitLink(target, ""));
    }

    private void Add(Control control) => _panel.Children.Add(control);

    private void AddTitle(string text) =>
        Add(new SelectableTextBlock { Text = Clean(text), FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });

    private void AddField(string caption, params Control[] values) => Add(CreateField(caption, values));

    private static StackPanel CreateField(string caption, params Control[] values)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = caption, Foreground = Palette.PaleText, FontSize = 12 });
        panel.Children.AddRange(values);
        return panel;
    }

    private void AddHash(string caption, ObjectId id) => AddField(caption, CreateHash(id), CreateCopyButton("Copy hash", id.ToString()));

    private static SelectableTextBlock CreateHash(ObjectId id) => new() { Text = id.ToString(), FontFamily = HashFont, FontSize = 12, TextWrapping = TextWrapping.Wrap };

    /// <summary>Control characters from the repository are not displayed.</summary>
    internal static string Clean(string text) => string.Concat(text.Select(c => char.IsControl(c) && c is not ('\n' or '\t') ? ' ' : c));

    private static SelectableTextBlock CreateText(string text, bool isPale = false)
    {
        var block = new SelectableTextBlock { Text = Clean(text), TextWrapping = TextWrapping.Wrap };
        if (isPale) block.Foreground = Palette.PaleText;
        return block;
    }

    private Button CreateCopyButton(string caption, string text)
    {
        var button = new Button { Content = caption, FontSize = 12, Padding = new Thickness(8, 2), Margin = new Thickness(0, 2, 0, 0) };
        button.Click += (_, _) => CopyRequested?.Invoke(text);
        return button;
    }

    private Control CreateCommitLink(ObjectId id, string note)
    {
        var suffix = note.Length > 0 ? $" ({note})" : "";
        return _content!.State.Commits.TryGetValue(id, out var commit)
            ? CreateLink($"{id.ToShortString()} {commit.Subject}{suffix}", new CommitSelection(id))
            : CreateText(id.ToShortString() + suffix);
    }

    private Button CreateLink(string text, Selection target)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = Clean(text), TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline },
            Foreground = Palette.Accent,
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 1),
            Tag = target
        };
        button.Click += (_, _) => LinkClicked?.Invoke(target);
        return button;
    }
}
