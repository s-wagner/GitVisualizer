using GitVisualizer.Core;
using GitVisualizer.Git;
using static GitVisualizer.Tests.GitComparison;

namespace GitVisualizer.Tests;

/// <summary>Creates repositories with Git and checks that the reader delivers the same data.</summary>
public class ReaderTests
{
    /// <summary>All combinations of Git versions and storage formats.</summary>
    public static TheoryData<GitExecutable, string, string> Formats
    {
        get
        {
            var data = new TheoryData<GitExecutable, string, string>();
            foreach (var git in GitExecutable.All)
                foreach (var objectFormat in new[] { "sha1", "sha256" })
                    foreach (var refFormat in git.SupportsReftable ? new[] { "files", "reftable" } : ["files"])
                        data.Add(git, objectFormat, refFormat);
            return data;
        }
    }

    public static TheoryData<GitExecutable> Gits => new(GitExecutable.All);

    [Theory, MemberData(nameof(Formats))]
    public void EmptyRepository(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        var state = AssertMatchesGit(repository);
        Assert.Equal(new Head("refs/heads/main", null), state.Head);
        Assert.Empty(state.Commits);
        Assert.Empty(state.Index!.Value);
    }

    [Theory, MemberData(nameof(Formats))]
    public void TypicalHistory(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        CreateHistory(repository);
        var loose = AssertMatchesGit(repository);
        Assert.NotEmpty(loose.UnreachableCommits);
        Assert.Equal(2, loose.Stashes.Length);

        repository.Git("gc", "-q");
        var packed = AssertMatchesGit(repository);
        Assert.Equal(loose.Commits.Keys.Order(), packed.Commits.Keys.Order());
        Assert.Equal(loose.UnreachableCommits.Order(), packed.UnreachableCommits.Order());
        Assert.Equal(loose.Refs, packed.Refs);

        // Changes after packing lead to a mixture of packed and single files.
        repository.Commit("After packing");
        repository.Git("branch", "-D", "topic");
        repository.Git("tag", "-f", "light", "HEAD");
        AssertMatchesGit(repository);

        repository.Git("reflog", "expire", "--expire=now", "--all");
        repository.Git("gc", "-q", "--prune=now");
        Assert.Empty(AssertMatchesGit(repository).UnreachableCommits);
    }

    private static void CreateHistory(TestRepository repository)
    {
        repository.Commit("Initial commit", "readme.md");
        repository.Commit("Add ümläut", "döcs/grüße 日本.txt", "Grüße\n");
        repository.Git("tag", "light");
        repository.Git("tag", "-a", "v1.0", "-m", "Version 1.0");
        repository.Git("tag", "-a", "nested", "-m", "Tag of a tag", "v1.0");
        repository.Git("tag", "a-tree", "HEAD^{tree}");
        repository.Git("switch", "-q", "-c", "feature");
        // Large similar files lead to deltas in packfiles.
        for (var i = 0; i < 12; i++)
            repository.Commit($"Feature {i}\n\nBody with\nseveral lines", "src/deep/large.txt", string.Concat(Enumerable.Range(i, 3000).Select(n => $"Line {n * n}\n")));
        repository.Git("switch", "-q", "main");
        repository.Commit("On main", "main.txt");
        repository.Git("merge", "-q", "--no-ff", "-m", "Merge feature", "feature");
        foreach (var name in new[] { "a", "b", "topic" })
        {
            repository.Git("switch", "-q", "-c", name, "main~1");
            repository.Commit("Branch " + name, name + ".txt");
        }
        repository.Git("switch", "-q", "main");
        repository.Git("merge", "-q", "-m", "Octopus", "a", "b", "topic");
        repository.Git("switch", "-q", "topic");
        repository.Commit("To be rebased", "rebased.txt");
        repository.Git("rebase", "-q", "main");
        repository.Git("switch", "-q", "main");
        repository.Commit("Wrong mesage", "x.txt");
        repository.Git("commit", "-q", "--amend", "-m", "Right message");
        repository.Commit("One", "y.txt");
        repository.Commit("Two", "y.txt");
        repository.Git("reset", "-q", "--hard", "HEAD~2");
        repository.Git("commit", "-q", "--allow-empty", "-m", "Empty");
        repository.Git("-c", "i18n.commitEncoding=ISO-8859-1", "commit", "-q", "--allow-empty", "-m", "Plain");
        repository.Git("commit", "-q", "--allow-empty", "--allow-empty-message", "-m", "");
        for (var i = 0; i < 2; i++)
        {
            repository.Write("main.txt", $"stashed {i}\n");
            repository.Git("stash", "push", "-q", "-m", $"Stash {i}");
        }
        repository.Git("switch", "-q", "--orphan", "separate");
        repository.Commit("Second root", "root.txt");
        repository.Git("notes", "add", "-m", "A note");
        repository.Git("switch", "-q", "main");
        foreach (var content in new[] { "first\n", "second\n" })
        {
            repository.Write("staged.txt", content);
            repository.Git("add", "staged.txt");
        }
    }

    [Theory, MemberData(nameof(Formats))]
    public void ConflictsAndOperations(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        repository.Commit("Base");
        repository.Git("switch", "-q", "-c", "other");
        var other = repository.Commit("Other");
        repository.Git("switch", "-q", "main");
        repository.Commit("Main");

        Check(RepositoryOperations.Merge, ["merge", "other"], ["merge", "--abort"]);
        Check(RepositoryOperations.CherryPick, ["cherry-pick", other], ["cherry-pick", "--abort"]);
        Check(RepositoryOperations.Revert, ["revert", "--no-edit", "HEAD~1"], ["revert", "--abort"]);
        Check(RepositoryOperations.Rebase, ["rebase", "other"], ["rebase", "--abort"], allowMore: true);
        Check(RepositoryOperations.Rebase, ["rebase", "--apply", "other"], ["rebase", "--abort"]);
        repository.Git("bisect", "start");
        Assert.Equal(RepositoryOperations.Bisect, AssertMatchesGit(repository).Operations);

        void Check(RepositoryOperations expected, string[] start, string[] abort, bool allowMore = false)
        {
            repository.GitMayFail(start);
            var state = AssertMatchesGit(repository);
            if (allowMore) Assert.True(state.Operations.HasFlag(expected), $"{string.Join(' ', start)}: {state.Operations}");
            else Assert.Equal(expected, state.Operations);
            Assert.Contains(state.Index!.Value, entry => entry.Stage > 0);
            repository.Git(abort);
            Assert.Equal(RepositoryOperations.None, AssertMatchesGit(repository).Operations);
        }
    }

    [Theory, MemberData(nameof(Formats))]
    public void IndexVersions(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        for (var i = 0; i < 30; i++) repository.Write($"directory/{new string('x', i)}file{i}.txt", $"{i}\n");
        repository.Git("add", ".");
        foreach (var version in new[] { "2", "4" })
        {
            repository.Git("update-index", "--index-version", version);
            Assert.Equal(30, AssertMatchesGit(repository).Index!.Value.Length);
        }
        repository.Git("update-index", "--index-version", "2");
        repository.Write("later.txt", "not yet added\n");
        repository.Git("add", "-N", "later.txt"); // Requires version 3.
        Assert.Single(AssertMatchesGit(repository).Index!.Value, entry => entry.IntentToAdd);
    }

    [Theory, MemberData(nameof(Formats))]
    public void Worktrees(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        repository.Commit("One");
        var linked = repository.At(Path.Combine(repository.BaseDirectory, "linked"));
        repository.Git("worktree", "add", "-q", "--detach", linked.Root);
        linked.Commit("Detached in worktree");
        repository.Commit("Two");

        var main = AssertMatchesGit(repository);
        Assert.Empty(main.UnreachableCommits);
        Assert.True(Assert.Single(main.OtherWorktrees).Head.IsDetached);
        var other = AssertMatchesGit(linked);
        Assert.True(other.Head.IsDetached);
        Assert.Equal("refs/heads/main", Assert.Single(other.OtherWorktrees).Head.Branch);
    }

    [Theory, MemberData(nameof(Formats))]
    public void ClonesWithSharedOrMissingObjects(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        for (var i = 0; i < 5; i++) repository.Commit($"Commit {i}");
        var url = new Uri(repository.Root).AbsoluteUri;

        var shared = repository.At(Path.Combine(repository.BaseDirectory, "shared"));
        repository.Git("clone", "-q", "--shared", repository.Root, shared.Root);
        shared.Commit("Local");
        Assert.Equal(6, AssertMatchesGit(shared).Commits.Count);

        var shallow = repository.At(Path.Combine(repository.BaseDirectory, "shallow"));
        repository.Git("clone", "-q", "--depth", "2", url, shallow.Root);
        var state = AssertMatchesGit(shallow);
        Assert.Equal(2, state.Commits.Count);
        Assert.Single(state.ShallowCommits);
        Assert.Empty(state.MissingCommits);

        var bare = repository.At(Path.Combine(repository.BaseDirectory, "bare.git"));
        repository.Git("clone", "-q", "--bare", repository.Root, bare.Root);
        Assert.Null(AssertMatchesGit(bare).Index);
    }

    [Theory, MemberData(nameof(Formats))]
    public void UpstreamsAndDistances(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        for (var i = 0; i < 4; i++) repository.Commit($"Commit {i}");
        repository.Git("branch", "topic/ümläut");
        var clone = repository.At(Path.Combine(repository.BaseDirectory, "clone"));
        repository.Git("clone", "-q", repository.Root, clone.Root);
        clone.Git("switch", "-q", "topic/ümläut");
        clone.Git("switch", "-q", "-c", "local", "--track", "main");
        clone.Git("switch", "-q", "main");
        clone.Git("reset", "-q", "--hard", "HEAD~2");
        clone.Commit("Diverged");

        var tracking = Ancestry.GetTracking(AssertMatchesGit(clone));
        Assert.Equal(new Tracking("refs/remotes/origin/main", true, 1, 2), tracking["refs/heads/main"]);
        Assert.Equal(new Tracking("refs/heads/main", true, 2, 1), tracking["refs/heads/local"]);
        Assert.Equal(new Tracking("refs/remotes/origin/topic/ümläut", true, 0, 0), tracking["refs/heads/topic/ümläut"]);

        repository.Git("branch", "-D", "topic/ümläut");
        clone.Git("fetch", "-q", "--prune");
        Assert.False(Ancestry.GetTracking(AssertMatchesGit(clone))["refs/heads/topic/ümläut"].Exists);
    }

    [Theory, MemberData(nameof(Gits))]
    public void ChangedFiles(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Write("folder/a.txt", "a\n");
        repository.Write("folder/b.txt", "b\n");
        repository.Write("becomes-folder", "c\n");
        repository.Commit("One", "kept.txt");
        repository.Git("add", ".");
        repository.Git("commit", "-q", "-m", "Add folder");
        repository.Git("mv", "folder", "renamed");
        repository.Git("rm", "-q", "becomes-folder");
        repository.Write("becomes-folder/inner.txt", "new\n");
        repository.Git("add", ".");
        repository.Commit("Rename", "kept.txt", "changed\n");
        repository.Write("renamed/a.txt", "a changed\n");
        repository.Git("add", ".");
        repository.Git("mv", "renamed/a.txt", "renamed/c.txt");
        repository.Git("commit", "-q", "-m", "Rename and change");

        var state = AssertMatchesGit(repository);
        var reader = GitRepositoryReader.Open(repository.Root);
        var last = state.Commits[state.Head.Target!.Value];
        Assert.Equal([new FileChange(FileChangeKind.Deleted, "renamed/a.txt"), new FileChange(FileChangeKind.Added, "renamed/c.txt")],
            TreeComparison.Compare(state.Commits[last.Parents[0]].Tree, last.Tree, reader.ReadTree).Files);
    }

    [Theory, MemberData(nameof(Gits))]
    public void Submodule(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Commit("One");
        var library = repository.At(Path.Combine(repository.BaseDirectory, "library"));
        repository.Git("clone", "-q", repository.Root, library.Root);
        repository.Git("submodule", "add", "-q", library.Root, "library");
        repository.Git("commit", "-q", "-m", "Add submodule");
        Assert.Empty(AssertMatchesGit(repository).MissingCommits);
        AssertMatchesGit(repository.At(Path.Combine(repository.Root, "library")));
    }

    [Theory, MemberData(nameof(Gits))]
    public void OldPackIndexAndReferenceDeltas(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        CreateHistory(repository);
        repository.Git("-c", "pack.indexVersion=1", "-c", "repack.useDeltaBaseOffset=false", "repack", "-a", "-d", "-q");
        AssertMatchesGit(repository);
    }

    [Theory, MemberData(nameof(Gits))]
    public void ManyRefsAndStashes(GitExecutable git)
    {
        if (!git.SupportsReftable) return;
        using var repository = TestRepository.Create(git, refFormat: "reftable");
        repository.Commit("One");
        // The number requires several blocks and an index for refs as well as for logs.
        var commands = string.Concat(Enumerable.Range(0, 3000).Select(i => $"create refs/heads/group{i % 7}/branch-{i} HEAD\n"));
        repository.GitBytes(["update-ref", "--stdin"], commands);
        for (var i = 0; i < 3; i++)
        {
            repository.Write("file.txt", $"stash {i}\n");
            repository.Git("stash", "push", "-q");
        }
        repository.Git("stash", "drop", "-q", "stash@{1}");
        repository.Git("branch", "-D", "group1/branch-1");
        Assert.Equal(3001, AssertMatchesGit(repository).Refs.Length);
        repository.Git("pack-refs", "--all");
        AssertMatchesGit(repository);
    }

    [Theory, MemberData(nameof(Gits))]
    public void SubdirectoryBelongsToRepository(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Commit("One", "a/b/c.txt");
        Assert.Equal(repository.Root, GitRepositoryReader.Open(Path.Combine(repository.Root, "a", "b")).RootDirectory);
        Assert.Throws<NotARepositoryException>(() => GitRepositoryReader.Open(repository.BaseDirectory));
        Assert.Throws<RepositoryException>(() => GitRepositoryReader.Open(Path.Combine(repository.Root, "missing")));
    }

    [Theory, MemberData(nameof(Gits))]
    public void UnknownFormatIsRejected(GitExecutable git)
    {
        using var repository = TestRepository.Create(git);
        repository.Git("config", "core.repositoryFormatVersion", "1");
        repository.Git("config", "extensions.partialClone", "origin");
        GitRepositoryReader.Open(repository.Root);
        repository.Git("config", "extensions.futureFormat", "true");
        var exception = Assert.Throws<UnsupportedFormatException>(() => GitRepositoryReader.Open(repository.Root));
        Assert.Contains("futureformat", exception.Message);
    }

    /// <summary>The operating system does not accept every name, and none may lead out of the directory.</summary>
    [Theory]
    [InlineData("a\0b.ref")]
    [InlineData("../HEAD")]
    [InlineData("..")]
    public void InvalidNamesOfTablesAreReported(string name)
    {
        var git = GitExecutable.All.FirstOrDefault(git => git.SupportsReftable);
        Assert.SkipWhen(git is null, "This version of Git does not support reftable.");
        using var repository = TestRepository.Create(git, "sha1", "reftable");
        repository.Commit("One");
        File.WriteAllText(Path.Combine(repository.Root, ".git", "reftable", "tables.list"), name + "\n");
        var exception = Assert.Throws<RepositoryException>(() => GitRepositoryReader.Open(repository.Root).ReadState());
        Assert.StartsWith("The repository cannot be read", exception.Message);
    }

    [Theory, MemberData(nameof(Formats))]
    public void ReadingDoesNotChangeTheRepository(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        CreateHistory(repository);
        var before = Snapshot();
        var reader = GitRepositoryReader.Open(repository.Root);
        HistoryLayout.Create(reader.ReadReachableState());
        var state = reader.ReadState();
        reader.FindDanglingObjects(state);
        ReadChanges(reader, state);
        Assert.Equal(before, Snapshot());

        List<string> Snapshot() => new DirectoryInfo(repository.Root)
            .EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            // The time is queried again because Windows updates the times in directory listings with a delay.
            .Select(item => $"{item.FullName} {File.GetLastWriteTimeUtc(item.FullName):O} {(item is FileInfo file ? Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(file.FullName))) : "")}")
            .Order(StringComparer.Ordinal).ToList();
    }

    private static void ReadChanges(GitRepositoryReader reader, RepositoryState state)
    {
        IndexContent.Create(state, reader.ReadTree);
        foreach (var commit in state.Commits.Values.Take(10))
            TreeComparison.Compare(commit.Parents.IsEmpty ? null : state.Commits.GetValueOrDefault(commit.Parents[0])?.Tree, commit.Tree, reader.ReadTree);
        foreach (var r in state.Refs)
            if (r is { IsAnnotatedTag: true, Target: { } tag }) reader.ReadTag(tag);
    }

    [Theory, MemberData(nameof(Formats))]
    public void DamagedFilesNeverCrash(GitExecutable git, string objectFormat, string refFormat)
    {
        using var repository = TestRepository.Create(git, objectFormat, refFormat);
        CreateHistory(repository);
        repository.Git("gc", "-q");
        repository.Commit("Loose");
        var random = new Random(42);
        var files = new DirectoryInfo(Path.Combine(repository.Root, ".git")).GetFiles("*", SearchOption.AllDirectories)
            .Where(file => !file.FullName.Contains("hooks")).ToList();
        foreach (var file in files)
        {
            file.IsReadOnly = false;
            var original = File.ReadAllBytes(file.FullName);
            for (var variant = 0; variant < 12; variant++)
            {
                var damaged = (byte[])original.Clone();
                if (variant == 0) damaged = [];
                else if (variant < 4) damaged = damaged[..random.Next(damaged.Length)];
                else if (damaged.Length > 0) for (var i = 0; i < variant - 3; i++) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
                File.WriteAllBytes(file.FullName, damaged);
                try
                {
                    var reader = GitRepositoryReader.Open(repository.Root);
                    foreach (var state in new[] { reader.ReadReachableState(), reader.ReadState() })
                    {
                        Ancestry.GetTracking(state);
                        HistoryLayout.Create(state, options: new HistoryOptions { CollapseSections = true });
                        ReadChanges(reader, state);
                    }
                    reader.FindDanglingObjects(reader.ReadState());
                }
                catch (RepositoryException)
                {
                    // A readable message is the expected result if nothing can be displayed.
                }
            }
            File.WriteAllBytes(file.FullName, original);
        }
        AssertMatchesGit(repository);
    }
}
