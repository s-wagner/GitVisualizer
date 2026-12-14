namespace GitVisualizer.Core;

/// <summary>Finds changes that were staged or are no longer staged.</summary>
internal sealed class IndexComparison
{
    /// <summary>Content of a file, null if the file does not exist.</summary>
    private readonly record struct Content(ObjectId Id, int Mode);

    private sealed class Snapshot
    {
        private readonly Dictionary<string, Content> _entries;
        private readonly Func<ObjectId, Tree?> _readTree;

        public Snapshot(RepositoryState state, Func<ObjectId, Tree?> readTree)
        {
            _readTree = readTree;
            var index = state.Index!.Value;
            // An entry created with "git add --intent-to-add" does not contain any change yet.
            _entries = index.Where(entry => entry is { Stage: 0, IntentToAdd: false }).DistinctBy(entry => entry.Path).ToDictionary(entry => entry.Path, entry => new Content(entry.Id, entry.Mode));
            Conflicts = index.Where(entry => entry.Stage > 0).Select(entry => entry.Path).ToHashSet();
            Tree = state.Head.Target is { } head ? state.Commits.GetValueOrDefault(head)?.Tree : null;
            IsUsable = state.Head.Target is null || Tree is not null;
        }

        public bool IsUsable { get; }
        public ObjectId? Tree { get; }
        public HashSet<string> Conflicts { get; }
        public IEnumerable<string> Paths => _entries.Keys.Concat(Conflicts);

        public Content? Find(string path) => _entries.TryGetValue(path, out var entry) ? entry : null;

        /// <returns>False if a tree is missing.</returns>
        public bool TryFindCommitted(string path, out Content? content)
        {
            content = null;
            if (Tree is not { } id) return true;
            var names = path.Split('/');
            for (var i = 0; i < names.Length; i++)
            {
                if (_readTree(id) is not { } tree) return false;
                var entry = tree.Entries.FirstOrDefault(entry => entry.Name == names[i]);
                var isLast = i == names.Length - 1;
                if (entry is null || entry.IsTree == isLast) return true;
                if (isLast) content = new Content(entry.Id, entry.Mode);
                id = entry.Id;
            }
            return true;
        }
    }

    public static IEnumerable<string> Compare(RepositoryState before, RepositoryState after, Func<ObjectId, Tree?> readTree, int maxFiles)
    {
        if (before.Index is not { } oldIndex || after.Index is not { } newIndex) return [];
        var old = new Snapshot(before, readTree);
        var current = new Snapshot(after, readTree);
        if (!old.IsUsable || !current.IsUsable || old.Tree == current.Tree && oldIndex.SequenceEqual(newIndex)) return [];

        var paths = old.Paths.Union(current.Paths)
            .Where(path => old.Find(path) != current.Find(path) || old.Conflicts.Contains(path) != current.Conflicts.Contains(path)).ToHashSet();
        if (old.Tree != current.Tree)
        {
            var changes = current.Tree is { } tree ? TreeComparison.Compare(old.Tree, tree, readTree) : TreeComparison.Compare(null, old.Tree!.Value, readTree);
            paths.UnionWith(changes.Files.SelectMany(change => new[] { change.Path, change.OldPath }).OfType<string>());
        }

        List<string> conflicts = [], resolved = [], staged = [], unstaged = [];
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            if (current.Conflicts.Contains(path))
            {
                if (!old.Conflicts.Contains(path)) conflicts.Add($"{path} has a merge conflict.");
                continue;
            }
            if (old.Conflicts.Contains(path))
            {
                resolved.Add($"{path} no longer has a merge conflict.");
                continue;
            }
            if (!old.TryFindCommitted(path, out var oldCommitted) || !current.TryFindCommitted(path, out var committed)) continue;
            var (oldEntry, entry) = (old.Find(path), current.Find(path));
            var wasStaged = oldEntry != oldCommitted;
            var isStaged = entry != committed;
            if (isStaged && (!wasStaged || entry != oldEntry))
                staged.Add(entry is null ? $"The deletion of {path} was staged." : wasStaged && oldEntry is not null ? $"{path} was staged again with other content." : $"{path} was staged.");
            // If the file has changed in the last commit, the staged change became a part of it.
            else if (wasStaged && !isStaged && oldCommitted == committed)
                unstaged.Add($"{path} is no longer staged.");
        }
        return
        [
            .. Limit(conflicts, "files have a merge conflict."), .. Limit(resolved, "files no longer have a merge conflict."),
            .. Limit(staged, "changes were staged."), .. Limit(unstaged, "changes are no longer staged.")
        ];

        IEnumerable<string> Limit(List<string> texts, string summary) => texts.Count > maxFiles ? [$"{texts.Count} {summary}"] : texts;
    }
}
