using System.Collections.Immutable;

namespace GitVisualizer.Core;

public enum FileChangeKind { Added, Modified, Deleted, Renamed }

/// <param name="OldPath">Only for renamed files.</param>
public sealed record FileChange(FileChangeKind Kind, string Path, string? OldPath = null);

/// <param name="Files">Sorted by path.</param>
/// <param name="IsComplete">False if a tree is missing or if there are too many changes.</param>
public sealed record TreeChanges(ImmutableArray<FileChange> Files, bool IsComplete);

/// <summary>Finds the files that differ between two trees.</summary>
public sealed class TreeComparison
{
    // Trees that contain each other many times could otherwise exhaust memory and stack.
    private const int MaxFiles = 100_000;
    private const int MaxDepth = 200;

    private readonly Func<ObjectId, Tree?> _readTree;
    private readonly List<(string Path, TreeEntry Entry)> _added = [];
    private readonly List<(string Path, TreeEntry Entry)> _deleted = [];
    private readonly List<FileChange> _changes = [];
    private bool _isComplete = true;

    private TreeComparison(Func<ObjectId, Tree?> readTree) => _readTree = readTree;

    /// <param name="oldTree">Null to regard all files as added.</param>
    /// <param name="readTree">Returns null if the tree is missing.</param>
    public static TreeChanges Compare(ObjectId? oldTree, ObjectId newTree, Func<ObjectId, Tree?> readTree)
    {
        var comparison = new TreeComparison(readTree);
        comparison.CompareTrees(oldTree, newTree, "", 0);
        comparison.FindRenames();
        return new TreeChanges([.. comparison._changes.OrderBy(change => change.Path, StringComparer.Ordinal)], comparison._isComplete);
    }

    private void CompareTrees(ObjectId? oldId, ObjectId? newId, string prefix, int depth)
    {
        if (oldId == newId) return;
        if (depth > MaxDepth || _added.Count + _deleted.Count + _changes.Count > MaxFiles)
        {
            _isComplete = false;
            return;
        }
        var oldEntries = ReadEntries(oldId);
        var newEntries = ReadEntries(newId);
        foreach (var name in newEntries.Keys.Union(oldEntries.Keys))
        {
            var path = prefix + name;
            var oldEntry = oldEntries.GetValueOrDefault(name);
            var newEntry = newEntries.GetValueOrDefault(name);
            if (oldEntry is { IsTree: true } || newEntry is { IsTree: true })
                CompareTrees(oldEntry is { IsTree: true } ? oldEntry.Id : null, newEntry is { IsTree: true } ? newEntry.Id : null, path + "/", depth + 1);

            var oldFile = oldEntry is { IsTree: false } ? oldEntry : null;
            var newFile = newEntry is { IsTree: false } ? newEntry : null;
            if (oldFile is null && newFile is not null) _added.Add((path, newFile));
            else if (oldFile is not null && newFile is null) _deleted.Add((path, oldFile));
            else if (oldFile != newFile) _changes.Add(new FileChange(FileChangeKind.Modified, path));
        }
    }

    private Dictionary<string, TreeEntry> ReadEntries(ObjectId? id)
    {
        var result = new Dictionary<string, TreeEntry>();
        if (id is null) return result;
        if (_readTree(id.Value) is not { } tree)
        {
            _isComplete = false;
            return result;
        }
        foreach (var entry in tree.Entries) result.TryAdd(entry.Name, entry);
        return result;
    }

    /// <summary>A file is only regarded as renamed if its content is unchanged.</summary>
    private void FindRenames()
    {
        var candidates = _deleted.Where(file => !file.Entry.IsSubmodule).OrderBy(file => file.Path, StringComparer.Ordinal)
            .GroupBy(file => file.Entry.Id).ToDictionary(group => group.Key, group => group.Select(file => file.Path).ToList());
        var renamed = new HashSet<string>();
        foreach (var (path, entry) in _added.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            if (entry.IsSubmodule || !candidates.TryGetValue(entry.Id, out var paths) || paths.Count == 0)
            {
                _changes.Add(new FileChange(FileChangeKind.Added, path));
                continue;
            }
            // If several files had this content, the one that kept its name was probably moved.
            var oldPath = paths.Find(candidate => GetFileName(candidate) == GetFileName(path)) ?? paths[0];
            paths.Remove(oldPath);
            renamed.Add(oldPath);
            _changes.Add(new FileChange(FileChangeKind.Renamed, path, oldPath));
        }
        _changes.AddRange(_deleted.Where(file => !renamed.Contains(file.Path)).Select(file => new FileChange(FileChangeKind.Deleted, file.Path)));
    }

    private static string GetFileName(string path) => path[(path.LastIndexOf('/') + 1)..];
}
