using System.Text;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

/// <summary>Compares the index with the last commit.</summary>
public class IndexTests
{
    public static TheoryData<GitExecutable> Executables => [.. GitExecutable.All];

    private static IndexContent Read(TestRepository repository)
    {
        var reader = GitRepositoryReader.Open(repository.Root);
        var state = reader.ReadState();
        GitComparison.CompareIndexContent(repository, reader, state);
        return IndexContent.Create(state, reader.ReadTree)!;
    }

    private static string[] Describe(IndexContent content) => [.. content.Changes.Select(change => $"{change.Kind} {change.Path}{(change.OldPath is null ? "" : $" from {change.OldPath}")}")];

    [Theory, MemberData(nameof(Executables))]
    public void FollowsAFileIntoTheCommit(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Write("notes.txt", "1\n");
        var content = Read(repository);
        Assert.Empty(content.Changes);
        Assert.Empty(content.Committed);

        repository.Git("add", "notes.txt");
        Assert.Equal(["Added notes.txt"], Describe(Read(repository)));
        repository.Git("commit", "-q", "-m", "One");
        content = Read(repository);
        Assert.Empty(content.Changes);
        Assert.Equal("notes.txt", Assert.Single(content.Committed).Path);
        Assert.Equal(content.Committed, content.Unchanged);

        // A change is only visible after "git add".
        repository.Write("notes.txt", "2\n");
        Assert.Empty(Read(repository).Changes);
        repository.Git("add", "notes.txt");
        var staged = Assert.Single(Read(repository).Changes);
        repository.Write("notes.txt", "3\n");
        repository.Git("add", "notes.txt");
        Assert.NotEqual(staged, Assert.Single(Read(repository).Changes));
        repository.Git("restore", "--staged", "notes.txt");
        Assert.Empty(Read(repository).Changes);
    }

    [Theory, MemberData(nameof(Executables))]
    public void KindsOfChanges(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        foreach (var name in new[] { "deleted", "modified", "renamed", "changed-and-renamed", "src/moved", "executable", "replaced", "both" }) repository.Write(name, $"{name}\n");
        repository.Git("add", ".");
        repository.Git("commit", "-q", "-m", "One");
        repository.Git("rm", "-q", "deleted");
        repository.Write("modified", "new\n");
        repository.Git("mv", "renamed", "a-renamed");
        repository.Git("mv", "changed-and-renamed", "b-renamed");
        repository.Write("b-renamed", "new\n");
        repository.Git("mv", "src/moved", "moved");
        repository.Git("rm", "-q", "replaced");
        repository.Write("replaced/inside", "ümläut\n");
        repository.Git("add", ".");
        repository.Git("update-index", "--chmod=+x", "executable");
        repository.Write("intended", "x\n");
        repository.Git("add", "-N", "intended");
        // The file is still in the commit, but the index does not contain its content.
        repository.Git("rm", "-q", "--cached", "both");
        repository.Git("add", "-N", "both");
        Assert.Equal(
        [
            "Renamed a-renamed from renamed", "Added b-renamed", "Deleted both", "Deleted changed-and-renamed", "Deleted deleted", "Modified executable",
            "Modified modified", "Renamed moved from src/moved", "Deleted replaced", "Added replaced/inside"
        ], Describe(Read(repository)));
    }

    [Theory, MemberData(nameof(Executables))]
    public void Conflicts(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Commit("Base");
        repository.Commit("Removed later", "removed.txt");
        repository.Git("switch", "-q", "-c", "other");
        repository.Commit("Other", "file.txt");
        repository.Commit("Other again", "removed.txt", "other\n");
        repository.Commit("No conflict", "new.txt");
        repository.Git("switch", "-q", "main");
        repository.Commit("Main", "file.txt");
        repository.Git("rm", "-q", "removed.txt");
        repository.Git("commit", "-q", "-m", "Remove");
        repository.GitMayFail("merge", "-q", "other");
        Assert.Equal(["Conflicted file.txt", "Added new.txt", "Conflicted removed.txt"], Describe(Read(repository)));
        repository.Git("add", "file.txt");
        repository.Git("rm", "-q", "removed.txt");
        Assert.Equal(["Modified file.txt", "Added new.txt"], Describe(Read(repository)));
    }

    [Theory, MemberData(nameof(Executables))]
    public void SparseIndexContainsAllFiles(GitExecutable git)
    {
        Assert.SkipWhen(git.Version < new Version(2, 32), "This version of Git does not support a sparse index.");
        using var repository = TestRepository.Create(git);
        foreach (var name in new[] { "root", "a/1", "a/deep/2", "b/3", "b/deep/4" }) repository.Write(name, $"{name}\n");
        repository.Git("add", ".");
        repository.Git("commit", "-q", "-m", "One");
        var reader = GitRepositoryReader.Open(repository.Root);
        var before = reader.ReadState();
        repository.Git("sparse-checkout", "init", "--cone", "--sparse-index");
        repository.Git("sparse-checkout", "set", "a");
        var state = reader.ReadState();
        Assert.Contains(state.Index!.Value, entry => entry.Path == "b/");
        Assert.Equal(5, Read(repository).Unchanged.Length);
        // The content is the same as before, it is only stored in another way.
        Assert.Empty(StateComparison.Compare(before, state, reader.ReadTree, DateTimeOffset.Now));
    }

    [Theory, MemberData(nameof(Executables))]
    public void UnusableDataIsExplained(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Commit("One", "src/a.txt");
        repository.Commit("Two", "b.txt");
        repository.Write("b.txt", "new\n");
        repository.Git("add", ".");
        var reader = GitRepositoryReader.Open(repository.Root);
        repository.Git("update-index", "--split-index");
        var state = reader.ReadState();
        var content = IndexContent.Create(state, reader.ReadTree)!;
        Assert.Equal("A split index is not supported.", state.IndexProblem);
        Assert.Empty(content.Changes);
        Assert.Equal(2, content.Committed.Length);
        repository.Git("update-index", "--no-split-index");

        // Files of a missing directory are not regarded as added.
        var tree = repository.Git("rev-parse", "HEAD:src");
        var file = new FileInfo(Path.Combine(repository.Root, ".git", "objects", tree[..2], tree[2..])) { IsReadOnly = false };
        file.Delete();
        reader = GitRepositoryReader.Open(repository.Root);
        content = IndexContent.Create(reader.ReadState(), reader.ReadTree)!;
        Assert.False(content.IsComplete);
        Assert.Equal(["Modified b.txt"], Describe(content));
        Assert.Empty(content.Unchanged);

        // Without the commit nothing can be compared.
        state = reader.ReadState();
        content = IndexContent.Create(state with { Commits = state.Commits.Clear() }, reader.ReadTree)!;
        Assert.False(content.IsComplete);
        Assert.Empty(content.Changes);
    }

    [Theory, MemberData(nameof(Executables))]
    public void OldPermissionsAreNoChange(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Commit("One");
        var blob = Convert.FromHexString(repository.Git("rev-parse", "HEAD:file.txt"));
        // Early versions of Git wrote such trees, today they can only be created directly.
        var data = Path.Combine(repository.BaseDirectory, "tree");
        File.WriteAllBytes(data, [.. Encoding.ASCII.GetBytes("100664 file.txt\0"), .. blob]);
        var tree = repository.Git("hash-object", "-t", "tree", "-w", "--literally", data);
        repository.Git("reset", "-q", "--soft", repository.Git("commit-tree", "-m", "Old", tree));
        Assert.Empty(Read(repository).Changes);
    }
}
