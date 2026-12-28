namespace PRTester.Infrastructure;

public sealed record ConflictFile(string Path, string LastAuthor, string? Url = null);

public sealed record MergeCheck(string Branch, string Target, bool Clean, int Ahead, int Behind, IReadOnlyList<ConflictFile> Conflicts, string Details, string? BranchUrl = null);

/// <summary>N1: simula o merge só com objetos git (merge-tree), sem checkout e sem tocar no clone.</summary>
public sealed class MergeService
{
    public async Task<MergeCheck> CheckAsync(string mirror, string branch, string target, CancellationToken ct)
    {
        foreach (var r in new[] { branch, target })
        {
            var probe = new List<string>();
            if (await ProcRunner.RunLinesAsync("git", ["-C", mirror, "rev-parse", "--verify", "--quiet", "refs/heads/" + r + "^{commit}"], mirror, probe.Add, ct) != 0)
                throw new InvalidOperationException($"'{r}' não existe no remoto (branch só local?). Faça push do branch para simular o merge.");
        }
        var lines = new List<string>();
        var code = await ProcRunner.RunLinesAsync("git",
            ["-C", mirror, "merge-tree", "--write-tree", "--name-only", "--no-messages", target, branch], mirror, lines.Add, ct);
        if (code > 1) throw new InvalidOperationException("git merge-tree falhou: " + string.Join(" | ", lines));

        var files = code == 0 ? [] : lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).Distinct().ToList();
        var web = await WebBaseAsync(mirror, ct);
        var branchUrl = web is null ? null : $"{web}/tree/{EscapePath(branch)}";
        var conflicts = new List<ConflictFile>();
        foreach (var f in files)
        {
            var author = (await GitCli.RunAsync(mirror, ct, "log", "-1", "--format=%an", branch, "--", f)).Trim();
            conflicts.Add(new ConflictFile(f, author.Length > 0 ? author : "?", web is null ? null : $"{web}/blob/{EscapePath(branch)}/{EscapePath(f)}"));
        }

        var counts = (await GitCli.RunAsync(mirror, ct, "rev-list", "--left-right", "--count", $"{target}...{branch}")).Trim().Split('\t', ' ');
        var behind = int.Parse(counts[0]); var ahead = int.Parse(counts[1]);
        return new MergeCheck(branch, target, code == 0, ahead, behind, conflicts,
            code == 0 ? "Merge limpo (sem conflito de texto)." : $"{conflicts.Count} arquivo(s) em conflito.", branchUrl);
    }

    /// <summary>Cria (só nos objetos do espelho) o commit do merge, sem ref e sem checkout. Só chamar com merge limpo.</summary>
    public async Task<string> CommitAsync(string mirror, string targetSha, string branchSha, CancellationToken ct)
    {
        var tree = (await GitCli.RunAsync(mirror, ct, "merge-tree", "--write-tree", "--no-messages", targetSha, branchSha)).Split('\n')[0].Trim();
        return (await GitCli.RunAsync(mirror, ct, "-c", "user.name=PRTester", "-c", "user.email=prtester@local",
            "commit-tree", tree, "-p", targetSha, "-p", branchSha, "-m", "PRTester: merge de teste")).Trim();
    }

    /// <summary>Só responde se há conflito; null quando um dos branches não está no espelho.</summary>
    public async Task<bool?> ConflictsAsync(string mirror, string branch, string target, CancellationToken ct)
    {
        if (branch.StartsWith('-') || target.StartsWith('-')) return null;
        var code = await ProcRunner.RunLinesAsync("git",
            ["-C", mirror, "merge-tree", "--write-tree", "--no-messages", "refs/heads/" + target, "refs/heads/" + branch], mirror, _ => { }, ct);
        return code switch { 0 => false, 1 => true, _ => null };
    }

    /// <summary>URL web do repositório (só github.com) a partir do origin do espelho; null para outros hosts.</summary>
    private static async Task<string?> WebBaseAsync(string mirror, CancellationToken ct)
    {
        try
        {
            var origin = (await GitCli.RunAsync(mirror, ct, "config", "--get", "remote.origin.url")).Trim();
            var n = RepoUrl.Normalize(origin);
            return n.StartsWith("https://github.com/", StringComparison.Ordinal) ? n : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    private static string EscapePath(string p) => string.Join("/", p.Split('/').Select(Uri.EscapeDataString));

}
