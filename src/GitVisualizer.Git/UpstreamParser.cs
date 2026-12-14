using System.Collections.Immutable;

namespace GitVisualizer.Git;

/// <summary>Determines the upstream of local branches from the config file.</summary>
internal static class UpstreamParser
{
    private const string BranchPrefix = "refs/heads/";

    /// <returns>Full name of the remote-tracking branch for every branch that has an upstream.</returns>
    public static ImmutableDictionary<string, string> Parse(GitConfig config, IEnumerable<string> refNames)
    {
        var result = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var name in refNames)
        {
            if (!name.StartsWith(BranchPrefix, StringComparison.Ordinal)) continue;
            var section = $"branch.{name[BranchPrefix.Length..]}";
            if (config[$"{section}.remote"] is not { } remote || config[$"{section}.merge"] is not { } merge) continue;
            // A dot stands for the repository itself.
            var upstream = remote == "." ? merge : config.GetAll($"remote.{remote}.fetch").Select(spec => Map(spec, merge)).FirstOrDefault(n => n is not null);
            if (upstream is not null) result[name] = upstream;
        }
        return result.ToImmutable();
    }

    /// <summary>Applies a rule like +refs/heads/*:refs/remotes/origin/*.</summary>
    private static string? Map(string specification, string name)
    {
        var parts = specification.TrimStart('+').Split(':');
        if (parts is not [var source, { Length: > 0 } target]) return null;
        var star = source.IndexOf('*');
        if (star < 0) return source == name ? target : null;
        var (prefix, suffix) = (source[..star], source[(star + 1)..]);
        if (name.Length < prefix.Length + suffix.Length
            || !name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal)) return null;
        return target.Replace("*", name[prefix.Length..^suffix.Length]);
    }
}
