using PRTester.Domain;

namespace PRTester.Infrastructure;

public sealed record Gate(string Label, bool Ok, string? Detail = null);

/// <summary>O que falta para aceitar a PR do teste. CanUpdate = o branch está atrás do destino e dá para atualizar.</summary>
public sealed record AcceptStatus(PullDetail? Pull, IReadOnlyList<Gate> Gates, bool CanAccept, bool CanUpdate, int Behind);

/// <summary>Única parte que altera o repositório remoto (exceção à R1): só por clique, com tudo conferido aqui.</summary>
public sealed class AcceptService(ReviewService review, IntegrationService github, HistoryStore history)
{
    public async Task<AcceptStatus> CheckAsync(RepoConfig repo, HistoryEntry e, CancellationToken ct)
    {
        var r = await review.CheckAsync(repo.MirrorPath, e, ct);
        var found = await github.FindPullRequestAsync(repo.Url, e.Branch, ct, e.Target);
        if (found is null)
            return new(null, [new("PR aberta deste branch", false, e.Target is null
                ? "Rode o teste em \"Isolado + merge\" com o destino da PR."
                : $"Não há PR aberta de {e.Branch} para {e.Target} (confira se o destino do teste é o da PR).")], false, false, 0);

        var pr = await github.GetPullRequestAsync(repo.Url, found.Number, ct);
        var behind = int.Parse((await GitCli.RunAsync(repo.MirrorPath, ct, "rev-list", "--count", $"{pr.HeadSha}..refs/heads/{pr.Base}")).Trim());
        List<Gate> gates =
        [
            new("Remoto conferido agora", r.Warning is null, r.Warning),
            new("PR aberta e fora de rascunho", pr.Open && !pr.Draft, pr.Draft ? "A PR está em rascunho." : pr.Open ? null : "A PR não está mais aberta."),
            new($"Testado o resultado do merge com {pr.Base}", e.Merged && e.Target == pr.Base, e.Merged && e.Target == pr.Base ? null : "Rode em \"Isolado + merge\", destino da PR, com \"Rodar o resultado do merge\"."),
            new("Teste passou", ReviewService.Passed(e), ReviewService.Passed(e) ? null : e.Outcome),
            new("Você clicou em \"Aprovei o teste\"", e.ApprovedAt is not null),
            new("Sem commit novo no branch desde o teste", !r.BranchMoved && pr.HeadSha == e.FullSha, !r.BranchMoved && pr.HeadSha == e.FullSha ? null : "Teste de novo."),
            new("Destino igual ao testado", !r.TargetMoved, r.TargetMoved ? $"{r.TargetCommits} commit(s) novos em {pr.Base}: teste de novo." : null),
            new($"Branch atualizado com {pr.Base}", behind == 0, behind == 0 ? null : $"{behind} commit(s) atrás: atualize o branch e teste de novo."),
            new("GitHub libera o merge", pr.MergeableState is "clean" or "unstable" or "has_hooks", Explain(pr.MergeableState)),
        ];
        return new(pr, gates, gates.All(g => g.Ok), pr.Open && behind > 0 && pr.MergeableState != "dirty", behind);
    }

    /// <summary>Junta o destino no branch da PR (commit no GitHub). Depois disso é preciso testar de novo.</summary>
    public async Task UpdateBranchAsync(RepoConfig repo, HistoryEntry e, int number, CancellationToken ct)
    {
        var s = await CheckAsync(repo, e, ct);
        if (s.Pull?.Number != number || !s.CanUpdate) throw new InvalidOperationException("Não há o que atualizar nesta PR. Confira de novo.");
        await github.UpdateBranchAsync(repo.Url, number, s.Pull.HeadSha, ct);
    }

    public async Task<string> AcceptAsync(RepoConfig repo, HistoryEntry e, int number, CancellationToken ct)
    {
        var s = await CheckAsync(repo, e, ct);
        if (s.Pull?.Number != number) throw new InvalidOperationException("A PR mudou. Confira de novo.");
        if (!s.CanAccept) throw new InvalidOperationException("Não dá para aceitar: " + string.Join("; ", s.Gates.Where(g => !g.Ok).Select(g => g.Label)));
        var message = await github.SquashMergeAsync(repo.Url, number, e.FullSha!, $"{s.Pull.Title} (#{number})", ct);
        await history.UpdateAsync(e.Id, x => x with { AcceptedAt = DateTimeOffset.Now }, ct);
        return message;
    }

    private static string? Explain(string state) => state switch
    {
        "clean" or "has_hooks" => null,
        "unstable" => "Há verificação não obrigatória pendente ou falhando.",
        "blocked" => "Proteção do branch: falta revisão aprovada ou verificação obrigatória.",
        "behind" => "O GitHub exige o branch atualizado.",
        "dirty" => "Há conflito.",
        "draft" => "A PR está em rascunho.",
        _ => "O GitHub ainda está calculando: confira de novo em instantes.",
    };
}
