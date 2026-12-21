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

    /// <summary>
    /// Troca o autor pelo do primeiro commit exclusivo do branch (quem abriu o PR). A base é o branch de integração
    /// (main/master/develop) com MENOS commits à frente: hotfix saem de develop, não de master. Sem commits exclusivos
    /// ou falha → mantém o autor do último commit. Só os 60 mais recentes.
    /// </summary>
    private static async Task<IReadOnlyList<BranchInfo>> WithPrAuthorsAsync(string repoPath, IReadOnlyList<BranchInfo> branches, string prefix, CancellationToken ct)
    {
        var bases = new List<string>();
        foreach (var n in new[] { "main", "master", "develop" })
        {
            try { await GitCli.RunAsync(repoPath, ct, "rev-parse", "--verify", "--quiet", prefix + n); bases.Add(n); }
            catch (InvalidOperationException) { }
        }
        if (bases.Count == 0) return branches;
        using var gate = new SemaphoreSlim(6);
        var tasks = branches.Select(async (b, i) =>
        {
            if (i >= 60 || bases.Contains(b.Name)) return b;
            await gate.WaitAsync(ct);
            try
            {
                string? best = null; var bestCount = int.MaxValue;
                foreach (var bs in bases)
                {
                    var c = int.Parse((await GitCli.RunAsync(repoPath, ct, "rev-list", "--count", $"{prefix}{bs}..{prefix}{b.Name}")).Trim());
                    if (c < bestCount) { bestCount = c; best = bs; }
                }
                if (best is null || bestCount == 0 || bestCount > 500) return b;
                var first = (await GitCli.RunAsync(repoPath, ct, "log", "--no-merges", "--reverse", "--format=%an", $"{prefix}{best}..{prefix}{b.Name}"))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                return first is null ? b : b with { Author = first };
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { return b; }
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
