using System.Globalization;
using PRTester.Application;
using PRTester.Domain;

namespace PRTester.Infrastructure;

public sealed class GitService : IGitService
{
    public async Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string repoPath, CancellationToken ct)
    {
        var bare = Directory.Exists(Path.Combine(repoPath, ".git")) is false;
        var head = bare ? "" : (await GitCli.RunAsync(repoPath, ct, "rev-parse", "--abbrev-ref", "HEAD")).Trim();
        var raw = await GitCli.RunAsync(repoPath, ct, "for-each-ref", "--sort=-committerdate",
            "--format=%(refname:short)|%(objectname:short)|%(committerdate:iso-strict)|%(authorname)", bare ? "refs/heads" : "refs/remotes/origin");
        return await WithPrAuthorsAsync(repoPath, Parse(raw, head), bare ? "" : "origin/", ct);
    }

    /// <summary>Troca o autor pelo do primeiro commit do branch (quem abriu o PR). Só os 60 mais recentes; falha → mantém autor do último commit.</summary>
    private static async Task<IReadOnlyList<BranchInfo>> WithPrAuthorsAsync(string repoPath, IReadOnlyList<BranchInfo> branches, string prefix, CancellationToken ct)
    {
        string? baseRef = null;
        foreach (var c in prefix.Length == 0 ? new[] { "HEAD" } : new[] { "origin/HEAD", "origin/main", "origin/master", "origin/develop" })
        {
            try { await GitCli.RunAsync(repoPath, ct, "rev-parse", "--verify", "--quiet", c); baseRef = c; break; }
            catch (InvalidOperationException) { }
        }
        if (baseRef is null) return branches;
        using var gate = new SemaphoreSlim(6);
        var tasks = branches.Select(async (b, i) =>
        {
            if (i >= 60 || b.Name == baseRef || prefix + b.Name == baseRef) return b;
            await gate.WaitAsync(ct);
            try
            {
                var first = (await GitCli.RunAsync(repoPath, ct, "log", "--first-parent", "--no-merges", "--reverse", "--format=%an", "-n", "1000", $"{baseRef}..{prefix}{b.Name}"))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                return first is null ? b : b with { Author = first };
            }
            catch (InvalidOperationException) { return b; }
            finally { gate.Release(); }
        });
        return await Task.WhenAll(tasks);
    }

    public async Task<IReadOnlyList<BranchInfo>> ListLocalBranchesAsync(string clonePath, CancellationToken ct)
    {
        var head = (await GitCli.RunAsync(clonePath, ct, "rev-parse", "--abbrev-ref", "HEAD")).Trim();
        var raw = await GitCli.RunAsync(clonePath, ct, "for-each-ref", "--sort=-committerdate",
            "--format=%(refname:short)|%(objectname:short)|%(committerdate:iso-strict)|%(authorname)", "refs/heads");
        return Parse(raw, head);
    }

    public static IReadOnlyList<BranchInfo> Parse(string raw, string currentBranch) =>
        raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('|'))
            .Where(p => p.Length == 4 && p[0] != "origin" && p[0] != "origin/HEAD")
            .Select(p => new BranchInfo(p[0].StartsWith("origin/") ? p[0][7..] : p[0], p[1],
                DateTimeOffset.Parse(p[2], CultureInfo.InvariantCulture), p[3], (p[0].StartsWith("origin/") ? p[0][7..] : p[0]) == currentBranch))
            .OrderByDescending(b => b.LastCommit)
            .ToList();
}
