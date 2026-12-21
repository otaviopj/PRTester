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
        return Parse(raw, head);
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
