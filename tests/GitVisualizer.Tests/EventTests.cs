using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

/// <summary>Compares the states before and after real Git commands.</summary>
public class EventTests
{
    public static TheoryData<GitExecutable, string> RefFormats => MonitorTests.RefFormats;

    private sealed class Observer(TestRepository repository)
    {
        private readonly GitRepositoryReader _reader = GitRepositoryReader.Open(repository.Root);
        private RepositoryState? _state;

        public RepositoryState State => _state ??= _reader.ReadState();

        public List<RepositoryEvent> Events { get; private set; } = [];

        /// <summary>Executes the commands and returns the texts of the events, with hashes replaced by the first word of the commit message.</summary>
        public string[] Run(params string[] commands)
        {
            var before = State;
            foreach (var command in commands) repository.Git(command.Split(' '));
            return Observe(before);
        }

        public string[] Observe(RepositoryState before)
        {
            _state = _reader.ReadState();
            Events = [.. StateComparison.Compare(before, _state, _reader.ReadTree, DateTimeOffset.Now)];
            var names = before.Commits.SetItems(_state.Commits).Values.ToDictionary(commit => commit.Id.ToShortString(), commit => commit.Subject);
            return [.. Events.Select(item => names.Aggregate(item.Text, (text, pair) => text.Replace(pair.Key, $"<{pair.Value}>")))];
        }

        public string[] Commit(string message, string? path = null)
        {
            var before = State;
            repository.Commit(message, path ?? message + ".txt");
            return Observe(before);
        }
    }

    [Theory, MemberData(nameof(RefFormats))]
    public void DescribesBranches(GitExecutable git, string refFormat)
    {
        using var repository = TestRepository.Create(git, refFormat: refFormat);
        var observer = new Observer(repository);
        Assert.Equal(["New commit <A>. Branch main was created at <A>."], observer.Commit("A"));
        Assert.Equal(["New commit <B>. Branch main moved from <A> to <B>."], observer.Commit("B"));
        Assert.Equal(["refs/heads/main"], observer.Events[0].Refs);
        Assert.Equal([observer.State.Head.Target!.Value], observer.Events[0].Commits);
        Assert.Empty(observer.Run("status"));

        Assert.Equal(["Branch feature was created at <B>."], observer.Run("branch feature"));
        Assert.Equal(["HEAD now points to branch feature."], observer.Run("switch -q feature"));
        Assert.Equal(["HEAD", "refs/heads/feature"], observer.Events[0].Refs);
        var before = observer.State;
        repository.Commit("C", "C.txt");
        repository.Commit("D", "D.txt");
        Assert.Equal(["2 new commits. Branch feature moved from <B> to <D>."], observer.Observe(before));

        observer.Run("switch -q main");
        Assert.Equal(["Branch main was fast-forwarded to <D> (merge)."], observer.Run("merge -q feature"));
        Assert.Equal(["Branch main moved back to <B> (reset)."], observer.Run("reset -q --hard HEAD~2"));
        observer.Commit("E");
        Assert.Equal(["New merge commit <M> with 2 parents. Branch main moved from <E> to <M> (merge)."], observer.Run("merge -q -m M feature"));
        Assert.Equal(["Branch feature was renamed to topic."], observer.Run("branch -m feature topic"));
        Assert.Equal(["Branch main moved back to <E> (reset). 1 commit became unreachable."], observer.Run("reset -q --hard HEAD~1"));
        Assert.Equal(["Branch main moved forward to <M> (reset). 1 commit is reachable again."], observer.Run($"reset -q --hard {repository.Git("rev-parse", "ORIG_HEAD")}"));
        observer.Run("reset -q --hard HEAD~1");
        Assert.Equal(["Branch topic was deleted. It pointed to <D>. 2 commits became unreachable."], observer.Run("branch -q -D topic"));
        Assert.Equal(3, observer.Events[0].Commits.Distinct().Count() + observer.Events[0].Refs.Length);
        Assert.Equal(["6 branches were created."], observer.Run([.. Enumerable.Range(0, 6).Select(i => $"branch many{i}")]));
    }

    [Theory, MemberData(nameof(RefFormats))]
    public void DescribesRewrittenCommits(GitExecutable git, string refFormat)
    {
        using var repository = TestRepository.Create(git, refFormat: refFormat);
        var observer = new Observer(repository);
        observer.Commit("A");
        observer.Commit("Wrong");
        const string replaced = "Commit <Wrong> was replaced by <B> (amend). The old commit still exists but is unreachable.";
        var wrong = observer.State.Head.Target!.Value;
        Assert.Equal([replaced], observer.Run("commit -q --amend -m B"));
        Assert.Contains(wrong, observer.Events[0].Commits);
        var lost = LostCommit.Find(observer.State, wrong);
        Assert.True(lost.IsKept);
        Assert.Equal("refs/heads/main", lost.Cause!.RefName);
        Assert.Equal("commit (amend)", Reflog.GetOperation(lost.Cause.Message));

        observer.Run("switch -q -c feature HEAD~1");
        foreach (var name in new[] { "X", "Y", "Z" }) observer.Commit(name);
        var old = observer.State.Head.Target!.Value;
        // The subjects stay the same, so the texts are compared without the name of the commits.
        var text = Assert.Single(observer.Run("rebase -q main"));
        Assert.StartsWith("3 commits were recreated with new hashes on top of <B>. Branch feature moved from <Z> to <Z> (rebase). 3 commits became unreachable.", text);
        lost = LostCommit.Find(observer.State, observer.State.Commits[old].Parents[0]);
        Assert.Equal("refs/heads/feature", lost.Cause!.RefName);
        Assert.StartsWith("rebase", lost.Cause.Message);

        // Without any reflog the effect is still described, but no cause.
        repository.Git("reflog", "expire", "--expire=now", "--all");
        repository.Git("config", "core.logAllRefUpdates", "false");
        foreach (var log in refFormat == "files" ? Directory.GetFiles(Path.Combine(repository.Root, ".git", "logs"), "*", SearchOption.AllDirectories) : []) File.Delete(log);
        Assert.Empty(observer.Run("status"));
        lost = LostCommit.Find(observer.State, old);
        Assert.False(lost.IsKept);
        Assert.Null(lost.Cause);
        if (refFormat == "files") Assert.Equal(["Branch feature moved back to <B>. 3 commits became unreachable."], observer.Run("reset -q --hard main"));

        repository.Git("reflog", "expire", "--expire=now", "--all");
        var removed = repository.Git("prune", "-n", "--expire=now").Split('\n').Length;
        Assert.Equal([$"{removed} unreachable objects were removed from the repository."], observer.Run("gc -q --prune=now"));
        Assert.Empty(observer.State.UnreachableCommits);
    }

    [Theory, MemberData(nameof(RefFormats))]
    public void DescribesDetachedHead(GitExecutable git, string refFormat)
    {
        using var repository = TestRepository.Create(git, refFormat: refFormat);
        var observer = new Observer(repository);
        observer.Commit("A");
        observer.Commit("B");
        Assert.Equal(["HEAD now points directly to commit <A> (detached)."], observer.Run("switch -q --detach HEAD~1"));
        Assert.Equal(["New commit <C>. HEAD (detached) moved from <A> to <C>."], observer.Commit("C"));
        var id = observer.State.Head.Target!.Value;
        Assert.Equal(["HEAD now points to branch main. 1 commit became unreachable."], observer.Run("switch -q main"));
        var lost = LostCommit.Find(observer.State, id);
        Assert.Equal("HEAD", lost.Cause!.RefName);
        Assert.StartsWith("checkout: moving from ", lost.Cause.Message);
        Assert.Equal(["Branch rescue was created at <C>. 1 commit is reachable again."], observer.Run($"branch rescue {id}"));
        Assert.Equal(["HEAD now points to branch empty. This branch has no commits yet."], observer.Run("symbolic-ref HEAD refs/heads/empty").Where(text => text.StartsWith("HEAD")));
    }

    [Theory, MemberData(nameof(RefFormats))]
    public void DescribesOtherRefs(GitExecutable git, string refFormat)
    {
        using var origin = TestRepository.Create(git, refFormat: refFormat);
        origin.Commit("A");
        var repository = origin.At(Path.Combine(origin.BaseDirectory, "clone"));
        origin.Git("clone", "-q", origin.Root, repository.Root);
        origin.Commit("B");
        var observer = new Observer(repository);
        Assert.Equal(["New commit <B>. origin/main now points to <B> (last known state of the remote)."], observer.Run("fetch -q"));
        Assert.Equal(["Tag light was created at <A>."], observer.Run("tag light"));
        Assert.Equal(["Tag v1 was created at <A>."], observer.Run("tag -a v1 -m One"));
        Assert.Equal(["Tag light was deleted. It pointed to <A>."], observer.Run("tag -d light"));
        Assert.Equal(["Branch main has no upstream any more."], observer.Run("branch --unset-upstream"));
        Assert.Equal(["origin/main is now the upstream of branch main."], observer.Run("branch -q --set-upstream-to=origin/main"));
        Assert.Equal(["Branch main was fast-forwarded to <B> (pull)."], observer.Run("pull -q --ff-only"));

        repository.Write("A.txt", "changed\n");
        repository.Write("file.txt", "changed\n");
        Assert.Equal(["Changes were stashed as stash@{0}."], observer.Run("stash push -q"));
        Assert.Equal(["A stash entry was removed."], observer.Run("stash drop -q"));
        Assert.Equal(["Worktree linked was added. Its own HEAD points directly to commit <B> (detached)."],
            observer.Run($"worktree add -q --detach {Path.Combine(origin.BaseDirectory, "linked")}"));
        Assert.Equal(["Worktree linked was removed."], observer.Run("worktree remove linked"));
    }

    [Fact]
    public void DescribesIndex()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        var observer = new Observer(repository);
        repository.Write("notes.txt", "1\n");
        Assert.Equal(["notes.txt was staged."], observer.Run("add notes.txt"));
        Assert.Equal(["notes.txt is no longer staged."], observer.Run("rm -q --cached notes.txt"));
        Assert.Empty(observer.Run("add -N notes.txt"));
        observer.Run("add notes.txt");
        repository.Write("notes.txt", "2\n");
        Assert.Equal(["notes.txt was staged again with other content."], observer.Run("add notes.txt"));
        Assert.Equal(["New commit <A>. Branch main was created at <A>."], observer.Run("commit -q -m A"));

        repository.Write("src/deep/main.c", "1\n");
        observer.Run("add .", "commit -q -m B");
        Assert.Equal(["The deletion of src/deep/main.c was staged."], observer.Run("rm -q src/deep/main.c"));
        // Staged changes that survive the switch to another branch are not staged again.
        Assert.Equal(["Branch other was created at <B>.", "HEAD now points to branch other."], observer.Run("switch -q -c other"));
        Assert.Equal(["src/deep/main.c is no longer staged."], observer.Run("reset -q --hard"));
        // The commit contains the change, which was never staged before.
        repository.Write("notes.txt", "3\n");
        Assert.Equal(["New commit <C>. Branch other moved from <B> to <C>."], observer.Run("commit -q -a -m C"));
        Assert.Equal(["HEAD now points to branch main."], observer.Run("switch -q main"));
        Assert.Equal(["Branch other moved back to <B> (reset). 1 commit became unreachable.", "notes.txt was staged."],
            observer.Run("switch -q other", "reset -q --soft HEAD~1").Where(text => !text.StartsWith("HEAD")));
        observer.Run("commit -q -m C2", "switch -q main");

        repository.Write("notes.txt", "4\n");
        observer.Run("commit -q -a -m D");
        var before = observer.State;
        repository.GitMayFail("merge", "-q", "other");
        Assert.Equal(["A merge is in progress.", "notes.txt has a merge conflict."], observer.Observe(before));
        Assert.Equal(["The merge is no longer in progress.", "notes.txt no longer has a merge conflict."], observer.Run("merge --abort"));
        for (var i = 0; i < 5; i++) repository.Write($"many{i}.txt", "x\n");
        Assert.Equal(["5 changes were staged."], observer.Run("add ."));
    }

    [Fact]
    public void OnlyKnownOperationsAreCauses()
    {
        Assert.Equal("reset", Reflog.GetOperation("reset: moving to HEAD~1"));
        Assert.Equal("merge", Reflog.GetOperation("merge feature: Fast-forward"));
        Assert.Equal("rebase", Reflog.GetOperation("pull --rebase (finish): refs/heads/main onto 1234"));
        Assert.Equal("cherry-pick", Reflog.GetOperation("commit (cherry-pick): Message"));
        Assert.Null(Reflog.GetOperation("My own text: merge"));
        Assert.Null(Reflog.GetOperation(""));
    }
}
