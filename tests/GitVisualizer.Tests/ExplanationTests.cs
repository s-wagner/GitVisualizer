using GitVisualizer.App;
using GitVisualizer.Core;

namespace GitVisualizer.Tests;

public class ExplanationTests
{
    [Fact]
    public void AllLinksLeadToTheGlossary()
    {
        // Every kind of event needs an explanation, otherwise this throws an exception.
        var texts = Enum.GetValues<EventKind>().Select(Explanations.Explain).Concat(Explanations.Glossary.Values).Append(Explanations.Index).Append(Explanations.LastCommit).Append(Explanations.IndexObject)
            .Concat(Enum.GetValues<ObjectNodeKind>().SelectMany(kind => new[] { (1, false), (2, false), (1, true) },
                (kind, item) => Explanations.Explain(new ObjectNode(kind, null, 0, 0, false, item.Item2, false, ObjectUse.Unknown, null), item.Item1))).ToList();
        foreach (var text in texts)
        {
            Assert.All(RichText.FindLinks(text), link => Assert.True(Explanations.Glossary.ContainsKey(link.Term), $"Unknown term {link.Term}"));
            // Brackets that are not recognized as a link would be visible.
            Assert.Equal(text.Count(c => c is '[' or ']'), RichText.FindLinks(text).Count() * 2);
        }
        Assert.All(Explanations.Glossary, entry => Assert.DoesNotContain(RichText.FindLinks(entry.Value), link => link.Term.Equals(entry.Key, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ExplanationsFitTheElement()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        var root = repository.Commit("Root");
        repository.Commit("Second");
        repository.Git("branch", "other", "HEAD~1");
        repository.Git("tag", "light");
        repository.Git("tag", "-a", "v1", "-m", "Version");
        var lost = repository.Commit("Lost");
        repository.Git("reset", "-q", "--hard", "HEAD~1");
        repository.Write("file.txt", "stashed\n");
        repository.Git("stash", "push", "-q");
        repository.Git("update-ref", "refs/remotes/origin/main", "HEAD");
        repository.Git("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        repository.Git("update-ref", "refs/notes/x", "HEAD");
        var state = GitVisualizer.Git.GitRepositoryReader.Open(repository.Root).ReadState();

        string Commit(ObjectId id) => Explanations.Explain(state.Commits[id], state);
        string Named(string name) => Explanations.Explain(state.Refs.Single(r => r.Name == name), state);
        Assert.Contains("[root commit]", Commit(ObjectId.Parse(root)));
        Assert.Contains("[HEAD] leads to this commit", Commit(state.Head.Target!.Value));
        Assert.Contains("It is [unreachable]", Commit(ObjectId.Parse(lost)));
        Assert.Contains("entry of the [stash]", Commit(state.Stashes[0]));
        Assert.Contains("This one is the current branch", Named("refs/heads/main"));
        Assert.Contains("do not belong to a branch", Named("refs/heads/other"));
        Assert.Contains("lightweight", Named("refs/tags/light"));
        Assert.Contains("[annotated tag]", Named("refs/tags/v1"));
        Assert.Contains("last contacted", Named("refs/remotes/origin/main"));
        Assert.Contains("main branch of the [remote]", Named("refs/remotes/origin/HEAD"));
        Assert.Contains("another kind of [ref]", Named("refs/notes/x"));
        Assert.Contains("current [branch]", Explanations.Explain(new HeadSelection(null), state.Head));

        var texts = state.Commits.Values.Select(commit => Commit(commit.Id)).Concat(state.Refs.Select(r => Explanations.Explain(r, state)));
        Assert.All(texts.SelectMany(RichText.FindLinks), link => Assert.True(Explanations.Glossary.ContainsKey(link.Term), $"Unknown term {link.Term}"));
    }

    /// <summary>A picture must never be saved inside the repository, not even by a detour.</summary>
    [Fact]
    public void RecognizesPathsInsideTheRepository()
    {
        var directory = Directory.CreateTempSubdirectory("gitvisualizer-export-").FullName;
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(directory, "repo")).FullName;
            Assert.True(GraphExport.IsInside(Path.Combine(root, "a.png"), root));
            Assert.True(GraphExport.IsInside(Path.Combine(root, "new", "a.png"), root + Path.DirectorySeparatorChar));
            Assert.True(GraphExport.IsInside(Path.Combine(directory, "other", "..", "repo", "a.png"), root));
            Assert.False(GraphExport.IsInside(Path.Combine(directory, "a.png"), root));
            Assert.False(GraphExport.IsInside(Path.Combine(directory, "repo2", "a.png"), root));
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) Assert.True(GraphExport.IsInside(Path.Combine(directory, "REPO", "a.png"), root));
            var link = Path.Combine(directory, "link");
            try
            {
                Directory.CreateSymbolicLink(link, root);
            }
            catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
            {
                return; // Windows only allows this with special rights.
            }
            Assert.True(GraphExport.IsInside(Path.Combine(link, "a.png"), root));
            Assert.True(GraphExport.IsInside(Path.Combine(root, "a.png"), link));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
