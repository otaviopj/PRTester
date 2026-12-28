namespace PRTester.Infrastructure;

public sealed record NewCommit(string Sha, string Author, string Message);

/// <summary>O que mudou no remoto depois do teste.</summary>
public sealed record Review(bool Passed, DateTimeOffset? ApprovedAt, bool BranchMoved, IReadOnlyList<NewCommit> Commits, IReadOnlyList<string> Files, bool TargetMoved, int TargetCommits, string? Warning);

/// <summary>Compara o commit testado com o remoto atual (fetch no espelho; não altera nada no GitHub).</summary>
public sealed class ReviewService(WorktreeService worktrees)
{
    public static bool Passed(HistoryEntry e) => e.Outcome is "subiu" or "compilou";

    public async Task<Review> CheckAsync(string mirror, HistoryEntry e, CancellationToken ct)
    {
        if (e.FullSha is null) throw new InvalidOperationException("Teste feito em versão antiga: rode de novo para conferir commits e aprovar.");
        string? warning = null;
        try { await RepoService.FetchAsync(mirror, ct); }
        catch (InvalidOperationException x) { warning = "Sem acesso ao remoto; não dá para garantir que não há commit novo. " + x.Message.Split('\n')[0]; }

        var head = await HeadAsync(mirror, e.Branch, ct);
        List<NewCommit> commits = [];
        List<string> files = [];
        if (head != e.FullSha)
        {
            var log = await GitCli.RunAsync(mirror, ct, "log", "-20", "--format=%h%x09%an%x09%s", $"{e.FullSha}..{head}");
            commits = [.. log.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t', 3)).Select(p => new NewCommit(p[0], p[1], p[2]))];
            var diff = await GitCli.RunAsync(mirror, ct, "-c", "core.quotepath=false", "diff", "--name-only", e.FullSha, head);
            files = [.. diff.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Take(50)];
        }

        var targetMoved = false;
        var targetCommits = 0;
        if (e.Target is not null && e.FullTargetSha is not null)
        {
            var target = await HeadAsync(mirror, e.Target, ct);
            targetMoved = target != e.FullTargetSha;
            if (targetMoved) targetCommits = int.Parse((await GitCli.RunAsync(mirror, ct, "rev-list", "--count", $"{e.FullTargetSha}..{target}")).Trim());
        }
        return new Review(Passed(e), e.ApprovedAt, head != e.FullSha, commits, files, targetMoved, targetCommits, warning);
    }

    /// <summary>Só aprova teste que passou, com o branch ainda no commit testado e remoto conferido.</summary>
    public async Task EnsureCanApproveAsync(string mirror, HistoryEntry e, CancellationToken ct)
    {
        if (!Passed(e)) throw new InvalidOperationException("Só dá para aprovar um teste que compilou/subiu sem alertas.");
        var r = await CheckAsync(mirror, e, ct);
        if (r.Warning is not null) throw new InvalidOperationException(r.Warning);
        if (r.BranchMoved) throw new InvalidOperationException("O branch recebeu commits depois do teste: teste de novo antes de aprovar.");
    }

    private async Task<string> HeadAsync(string mirror, string branch, CancellationToken ct)
    {
        try { return await worktrees.ResolveShaAsync(mirror, "refs/heads/" + branch, ct); }
        catch (InvalidOperationException) { throw new InvalidOperationException($"'{branch}' não existe mais no remoto."); }
    }
}
