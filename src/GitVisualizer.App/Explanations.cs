using System.Collections.Immutable;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>
/// Explanations for people without experience with Git. Terms of the glossary are written in brackets: [branch] or, with another text, [branches|branch].
/// </summary>
internal static class Explanations
{
    /// <summary>Sorted by name.</summary>
    public static readonly ImmutableSortedDictionary<string, string> Glossary = new Dictionary<string, string>
    {
        ["Amend"] = "git commit --amend corrects the last [commit]. A commit can never be changed, so Git creates a new one with another [hash] and moves the [branch] to it. The old commit becomes [unreachable].",
        ["Annotated tag"] = "A [tag] that is stored as an [object] of its own. It contains a message, the name of the person who created it and a date. Such tags are usually used for releases.",
        ["Bare repository"] = "A [repository] without [working directory] and [index]. Servers use it, because nobody edits files there.",
        ["Blob"] = "The [object] that contains the content of a file. Its name and folder are not part of it, they are stored in a [tree]. Files with the same content share one blob.",
        ["Branch"] = "A movable pointer to a [commit], nothing more. A new commit moves the branch [HEAD] points to, all other branches stay where they are. Commits do not belong to a branch: a commit can be reached from several branches or from none.",
        ["Checkout"] = "Moves [HEAD] to another [branch] or [commit] and updates [index] and [working directory] accordingly. Today git switch is the usual command for it.",
        ["Clone"] = "A copy of a [repository] including its history. The original is remembered as the [remote] called origin.",
        ["Commit"] = "A snapshot of all files, together with a message, an author and a date. It points to its [parent], which is how the history is formed. A commit can never be changed, because its [hash] is calculated from its content.",
        ["Detached HEAD"] = "[HEAD] points directly to a [commit] instead of a [branch]. You can look around and even create commits. If you leave without creating a branch, such commits become [unreachable].",
        ["Fast-forward"] = "A [branch] is moved forward to a newer [commit] that already contains the whole history of the branch. Nothing has to be combined, so no new commit is needed.",
        ["Fetch"] = "git fetch downloads new [commits|commit] from a [remote] and moves the [remote-tracking branches|remote-tracking branch]. Your own branches stay where they are.",
        ["Garbage collection"] = "From time to time Git removes [unreachable] objects. Commits the [reflog] still knows are kept, usually for at least 30 days.",
        ["Hash"] = "The name of a [commit] or another [object]. It is calculated from the content: the same content always has the same hash, and any change leads to a different one. The first characters are usually sufficient to identify an object.",
        ["HEAD"] = "Tells Git where you are. Normally it points to a [branch], and this branch points to the last [commit]. The next commit is added there. If HEAD points directly to a commit, it is called a [detached HEAD].",
        ["Index"] = "The proposal for the next [commit], also called staging area. git add copies the content of a file from the [working directory] to the index, git commit turns the index into a commit. Later changes of the file are not part of it until you run git add again.",
        ["Merge"] = "Combines two lines of development. If both contain new commits, Git creates a [merge commit]. Otherwise a [fast-forward] is sufficient.",
        ["Merge commit"] = "A [commit] with more than one [parent]. It combines the histories of all of them. The first parent is the commit the branch pointed to before.",
        ["Merge conflict"] = "Both sides of a [merge] have changed the same part of a file, so Git cannot decide which version is correct. Edit the file and mark it as resolved with git add. Then git commit completes the merge.",
        ["Object"] = "Git stores everything as objects: [commits|commit], [trees|tree], [blobs|blob] and [annotated tags|annotated tag]. Each one is identified by its [hash] and can never be changed.",
        ["Parent"] = "The [commit] on which another commit is based. The arrows in the graph point from a commit to its parents, because only the child knows its parents and not the other way round.",
        ["Pull"] = "git pull is a [fetch] followed by a [merge] or a [rebase] of the current [branch].",
        ["Push"] = "git push sends [commits|commit] to a [remote] and moves the branch there. Afterwards the [remote-tracking branch] is up to date as well.",
        ["Reachable"] = "A [commit] is reachable if you can get to it by starting at a [ref] or [HEAD] and following the arrows to the [parents|parent]. Everything else is [unreachable].",
        ["Rebase"] = "Applies the [commits|commit] of a [branch] again on top of another commit. Since commits cannot be changed, Git creates new ones with other [hashes|hash]. The old ones become [unreachable].",
        ["Ref"] = "A name that points to a [commit], for example a [branch], a [tag] or a [remote-tracking branch].",
        ["Reflog"] = "The diary of a [repository]. It records where [HEAD] and the [branches|branch] pointed to before, so you can find [commits|commit] that became [unreachable]. It only exists in your own repository and is not transferred to a [remote].",
        ["Remote"] = "Another copy of the [repository], usually on a server. It is often called origin. Git only contacts it when you run a command like git fetch, git pull or git push.",
        ["Remote-tracking branch"] = "Remembers where a branch of a [remote] pointed to when Git last contacted it, for example origin/main. This is the last known state and not the current one. It is updated by [fetch], [pull] and [push].",
        ["Repository"] = "A project whose history is managed by Git. Everything is stored in the folder .git, which is usually inside the project folder.",
        ["Reset"] = "Moves the current [branch] to another [commit]. Commits that are left behind can become [unreachable], but are not deleted immediately. Depending on the option, [index] and [working directory] are changed as well.",
        ["Root commit"] = "A [commit] without a [parent], usually the first one of a [repository].",
        ["Shallow clone"] = "A [clone] that only contains the newest part of the history. The older [commits|commit] exist in the original repository but not here.",
        ["Stash"] = "A place to put unfinished changes aside. Git stores them as a special [commit] that does not belong to any [branch]. git stash pop brings them back.",
        ["Submodule"] = "Another [repository] inside of this one. Git only records which [commit] of it is used and not its files.",
        ["Tag"] = "A fixed name for a [commit], for example v1.0. In contrast to a [branch] it does not move. A lightweight tag is only a pointer, an [annotated tag] has a message of its own.",
        ["Tree"] = "The [object] that represents a folder. It contains the names of files and folders together with the [hashes|hash] of their [blobs|blob] and trees.",
        ["Unreachable"] = "No [ref] leads to this [commit] any more. This happens, for example, after [amend], [rebase] and [reset] or if a [branch] is deleted. Nothing is lost yet: the commit exists until the [garbage collection] removes it, and a new branch makes it [reachable] again.",
        ["Upstream"] = "The [branch] that belongs to a local branch, usually a [remote-tracking branch]. Git compares both to tell how many [commits|commit] you are ahead or behind.",
        ["Working directory"] = "The folder with the files you can see and edit. Git does not record changes there until you run git add. GitVisualizer does not display the working directory, so an edited file only appears here after git add.",
        ["Worktree"] = "An additional [working directory] of the same [repository], created with git worktree. Each one has its own [HEAD] and its own [index], but all share the same [commits|commit] and [branches|branch]."
    }.ToImmutableSortedDictionary(StringComparer.OrdinalIgnoreCase);

    private const string IndexPurpose =
        "The [index] is the proposal for the next [commit]. There are three places: you edit files in the [working directory], git add copies their content to the index, and git commit turns the index into a commit.\n";

    public const string IndexObject = IndexPurpose
        + "The index contains a name and the [hash] of a [blob] for every file. So git add already creates the blob, and git commit only adds the [trees|tree] and the commit.";

    public const string Index = IndexPurpose
        + "This list only contains files that differ from the last commit. GitVisualizer does not display the [working directory]. If you miss a change, you probably have not run git add yet. git status shows such files.";

    public const string LastCommit =
        "These are all files of the [commit] [HEAD] points to, not only the changed ones. Every commit is a complete snapshot of the project. Files that were not changed are stored only once and shared by all commits.";

    public static string Explain(Commit commit, RepositoryState state)
    {
        if (state.Stashes.Contains(commit.Id))
            return "This is an entry of the [stash]: changes that were put aside with git stash. Git stores them as a [commit], but it does not belong to any [branch]. git stash pop brings the changes back.";
        var text = commit.Parents.Length switch
        {
            0 => "This is a [root commit]. It has no [parent], so the history begins here.",
            1 => "This [commit] is a snapshot of all files at a certain time. The arrow leads to its [parent], on which it is based.",
            var count => $"This is a [merge commit]. It has {count} [parents|parent] and combines their histories. The thicker line leads to the first one, which is the [commit] the branch pointed to before the merge."
        };
        if (state.UnreachableCommits.Contains(commit.Id))
            return text + "\nIt is [unreachable]: no [branch] or other [ref] leads to it any more. If you still need it, git branch with a new name and this [hash] makes it reachable again.";
        if (state.ShallowCommits.Contains(commit.Id)) return text + "\nIts [parent] exists only in the original repository, because this is a [shallow clone].";
        return state.Head.Target == commit.Id ? text + "\n[HEAD] leads to this commit, so the next commit will have it as its parent." : text;
    }

    public static string Explain(Ref r, RepositoryState state) => r.Kind switch
    {
        RefKind.Branch when state.Head.Branch == r.Name =>
            "A [branch] is only a movable pointer to a [commit]. This one is the current branch because [HEAD] points to it. The next commit moves it.\nThe colors of the lines only help you to follow them. Commits do not belong to a branch.",
        RefKind.Branch =>
            "A [branch] is only a movable pointer to a [commit]. It stays here while you work on another branch. git switch makes it the current one.\nThe colors of the lines only help you to follow them. Commits do not belong to a branch.",
        RefKind.RemoteBranch when r.SymbolicTarget is not null =>
            "This [ref] points to the main branch of the [remote]. It is created by git clone and rarely changes.",
        RefKind.RemoteBranch =>
            "A [remote-tracking branch] remembers where the branch of the [remote] pointed to when Git last contacted it. Others may have continued in the meantime. git fetch updates it.",
        RefKind.Tag when r.IsAnnotatedTag =>
            "An [annotated tag] gives a [commit] a fixed name. It is an [object] of its own with a message, an author and a date. In contrast to a [branch] it does not move.",
        RefKind.Tag =>
            "A [tag] gives a [commit] a fixed name. This lightweight tag is only a pointer without any further information. In contrast to a [branch] it does not move.",
        _ => "This is another kind of [ref]. Git and other programs use such names for their own purposes, for example for notes."
    };

    /// <param name="nameCount">Number of different names under which the object is displayed.</param>
    public static string Explain(ObjectNode node, int nameCount) => node.Kind switch
    {
        ObjectNodeKind.Tree =>
            "A [tree] represents a folder. It contains names together with the [hashes|hash] of other trees and [blobs|blob], just like the content below. If nothing changes inside of a folder, the next [commit] uses the same tree again.",
        ObjectNodeKind.Tag =>
            "This is the [object] of an [annotated tag]. It contains a message and the [hash] of a [commit]. The [ref] with the name of the tag points to this object.",
        ObjectNodeKind.Submodule =>
            "This is a [commit] of another [repository], which is included as a [submodule]. Only its [hash] is stored here, so its content cannot be displayed.",
        _ when node.IsDangling =>
            "A [blob] contains the content of a file. This one is not used any more, for example because the file was staged again with other content. The [garbage collection] removes it after some time.",
        _ when nameCount > 1 =>
            "A [blob] contains the content of a file, but not its name. Several files have the same content here, so Git stores it only once. The names are part of the [trees|tree], therefore they are written at the lines.",
        _ =>
            "A [blob] contains the content of a file, but not its name. The name is part of the [tree], therefore it is written at the line. As long as the content is the same, all [commits|commit] use the same blob."
    };

    public static string Explain(HeadSelection selection, Head head)
    {
        var text = head switch
        {
            { IsDetached: true } => "[HEAD] tells Git where you are. Here it points directly to a [commit] instead of a [branch], which is called a [detached HEAD]. New commits would not belong to any branch. git switch with the name of a branch ends this.",
            { Target: null } => "[HEAD] tells Git where you are. It points to a [branch] that does not exist yet. A branch is a pointer to a [commit], so it needs the first commit.",
            _ => "[HEAD] tells Git where you are. It points to the current [branch], and the branch points to the last [commit]. The next commit moves the branch, and HEAD moves with it."
        };
        return selection.Worktree is null ? text : "This belongs to another [worktree]. " + text;
    }

    public static string Explain(EventKind kind) => kind switch
    {
        EventKind.NewCommit => "Git has stored a new [commit]. It points to the previous one as its [parent]. The current [branch] was moved to the new commit, [HEAD] still points to the branch.",
        EventKind.MergeCommit => "Both lines of development contained new commits, so Git has created a [merge commit] with more than one [parent]. Only the current [branch] was moved, the merged one stays where it was.",
        EventKind.FastForward => "The new position already contains the whole history of the [branch]. It was therefore only moved forward, without creating a new [commit]. This is called a [fast-forward].",
        EventKind.BranchMoved => "The [branch] now points to another [commit]. A branch is only a pointer, so the commits themselves have not changed.",
        EventKind.BranchMovedBack => "The [branch] now points to an earlier [commit], for example after a [reset]. Commits that were left behind are not deleted. If no other [ref] leads to them, they are [unreachable] and drawn with a dashed line.",
        EventKind.CommitReplaced => "A [commit] can never be changed. [Amend] has therefore created a new one with another [hash] and the same [parent]. The old commit still exists for some time, but is usually [unreachable].",
        EventKind.Rebased => "A [rebase] applies the same changes on top of another [commit]. Because the [parent] is part of a commit, these are new commits with other [hashes|hash]. The old ones become [unreachable], unless another [ref] leads to them.",
        EventKind.BranchCreated => "A new [branch] is only a new pointer to an existing [commit]. No files are copied. It becomes the current branch as soon as [HEAD] points to it.",
        EventKind.BranchDeleted => "Only the pointer was deleted. The [commits|commit] still exist, but they become [unreachable] if no other [ref] leads to them.",
        EventKind.BranchRenamed => "The [branch] has another name but still points to the same [commit].",
        EventKind.HeadSwitched => "[HEAD] points to another [branch], which is now the current one. [Index] and [working directory] were updated accordingly. The branches themselves have not moved.",
        EventKind.HeadDetached => "[HEAD] points directly to a [commit], which is called a [detached HEAD]. You can look around safely. Create a [branch] if you want to keep new commits.",
        EventKind.RemoteUpdated => "Git has contacted the [remote] and updated the [remote-tracking branch]. Your own [branches|branch] only move if you integrate the changes, for example with [merge], [rebase] or [pull].",
        EventKind.UpstreamChanged => "The [upstream] tells Git which branch belongs to a local [branch]. It is used by git pull, git push and git status.",
        EventKind.TagChanged => "A [tag] is a fixed name for a [commit]. Creating or deleting it does not change the commit.",
        EventKind.StashAdded => "Unfinished changes were put aside in the [stash]. Git stores them as a special [commit], which is drawn as a square.",
        EventKind.StashRemoved => "The entry was removed from the [stash], either because its changes were applied or because it was dropped.",
        EventKind.OtherRefChanged => "A [ref] that is neither a [branch] nor a [tag] has changed. Git and other programs use them for their own purposes.",
        EventKind.WorktreeChanged => "A [worktree] is an additional [working directory] of the same [repository] with its own [HEAD].",
        EventKind.OperationStarted => "Git has begun an operation that needs several steps. It waits for you, for example because of a [merge conflict]. git status shows how to continue or to cancel it.",
        EventKind.OperationEnded => "The operation was completed or cancelled.",
        EventKind.Staged => "git add has copied the content of the file to the [index]. It will be part of the next [commit]. If you edit the file again, you have to run git add again.",
        EventKind.Unstaged => "The [index] contains the same content as the last [commit] again, so the next commit will not change this file. The file in the [working directory] may still contain your changes.",
        EventKind.Conflict => "Both sides have changed the same part of the file, which is called a [merge conflict]. Edit the file to choose the correct version and then run git add.",
        EventKind.ConflictResolved => "The [index] contains exactly one version of the file again, so the [merge conflict] is resolved or the operation was cancelled.",
        EventKind.ReachabilityChanged => "Whether a [commit] is [reachable] depends only on the [refs|ref] and [HEAD]. The commits themselves have not changed.",
        EventKind.ObjectsRemoved => "The [garbage collection] has removed [unreachable] objects. They cannot be restored any more.",
        EventKind.Damaged => "Something that other [objects|object] refer to is missing. git fsck checks the [repository] and lists all problems.",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
