using System.Text;
using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

/// <summary>Relatório copiável para o dev: sai em todo teste, com sucesso ou falha, sem caminhos locais nem credenciais.</summary>
public static partial class TestReport
{
    public static bool IsError(string line) => ErrorRx().IsMatch(line);

    public static string Build(TestJob job, string? failure, string dataRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine(job.Target is null ? $"# Teste do branch `{job.Branch}`" : $"# Teste de merge: `{job.Branch}` → `{job.Target}`");
        sb.AppendLine();
        var m = job.Check;
        if (m?.BranchUrl is not null) sb.AppendLine($"- Branch: {m.BranchUrl}");
        sb.AppendLine($"- Commit testado: `{Short(job.Sha)}`" + (job.TargetSha is { } t ? $" · `{job.Target}` @ `{Short(t)}`" : ""));
        if (job.Merged) sb.AppendLine($"- Compilado e executado: **resultado do merge** (`{job.Target}` + `{job.Branch}`)");
        if (job.FetchWarning is not null) sb.AppendLine($"- ⚠ {job.FetchWarning}");
        sb.AppendLine($"- Resultado: **{Outcome(job, failure)}**");
        if (failure is not null) sb.AppendLine($"- Motivo: {failure}");
        if (job.Baseline is not null) sb.AppendLine($"- Comparação com o destino: {job.Baseline}");
        if (job.Profile is { } p) sb.AppendLine($"- Perfil de banco: {p.Name} ({p.Env})");
        foreach (var name in job.Projects)
        {
            var warning = job.Apps.FirstOrDefault(a => a.Project == name)?.Warning;
            var result = job.Results.GetValueOrDefault(name) switch
            {
                "built" => "compilou",
                "running" => "rodando",
                "running-with-error" => $"rodando com erro ({warning})",
                "error" => "erro de build",
                "executed" => "executado até o fim",
                "tested" or "tests-failed" => Describe(job.Tests[name]),
                _ => "não executado",
            };
            sb.AppendLine($"- {name}: {result}");
        }
        if (m is not null)
        {
            sb.AppendLine($"- Resultado do merge: **{(m.Clean ? "sem conflito" : "COM CONFLITO")}**");
            sb.AppendLine($"- `{m.Branch}` está {m.Ahead} commit(s) à frente e {m.Behind} atrás de `{m.Target}`.");
            if (job.MergeResults.Count > 0)
                sb.AppendLine("- Após merge (build): " + string.Join(", ", job.MergeResults.Select(kv => $"{kv.Key}={(kv.Value == "built" ? "compilou" : kv.Value == "error" ? "erro" : kv.Value == "tests-failed" ? "testes falharam" : kv.Value)}")));
        }
        if (job.Errors.Count > 0)
        {
            sb.AppendLine().AppendLine("## Erros de build").AppendLine("```");
            foreach (var e in job.Errors) sb.AppendLine(e);
            sb.AppendLine("```");
        }
        if (job.Tests.Values.Any(t => t.Failures.Count > 0))
        {
            sb.AppendLine().AppendLine("## Testes falhando");
            foreach (var (project, summary) in job.Tests)
                foreach (var f in summary.Failures) sb.AppendLine($"- {project}: `{f.Name}`: {f.Message}");
        }
        if (m is { Clean: false })
        {
            sb.AppendLine().AppendLine("## Arquivos em conflito");
            foreach (var c in m.Conflicts) sb.AppendLine($"- `{c.Path}` (último autor no branch: {c.LastAuthor})" + (c.Url is null ? "" : $" {c.Url}"));
            sb.AppendLine().AppendLine($"Sugestão: atualizar o branch com `{m.Target}` (`git merge {m.Target}`) e resolver os arquivos acima.");
        }
        return Sanitize(sb.ToString(), job.RepoId, dataRoot, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    public static string Outcome(TestJob job, string? failure) => failure is not null ? "FALHOU"
        : job.MergeResults.ContainsValue("error") ? "branch subiu, mas o build pós-merge FALHOU"
        : job.MergeResults.ContainsValue("tests-failed") ? "branch ok, mas os testes pós-merge FALHARAM"
        : job.Apps.Any(a => a.Warning is not null) ? "subiu com erro"
        : job.Tests.Values.Any(t => !t.Ok) ? "compilou, mas há testes falhando"
        : job.Apps.Count > 0 ? "subiu" : "compilou";

    private static string Describe(TestSummary t) => t.Error is not null ? $"testes: {t.Error}"
        : $"testes: {t.Passed} de {t.Total} passaram" + (t.Failed > 0 ? $", {t.Failed} falharam" : "");

    /// <summary>Caminhos do worktree viram relativos; perfil do Windows e credenciais em URL são ocultados.</summary>
    public static string Sanitize(string text, string repoId, string dataRoot, string userProfile)
    {
        foreach (var id in new[] { repoId + "-merge", repoId })
            text = text.Replace(Path.Combine(dataRoot, "work", id) + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase);
        if (userProfile.Length > 0) text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return UrlCredentials().Replace(text, "$1");
    }

    private static string Short(string sha) => sha[..Math.Min(10, sha.Length)];

    // Formatos do MSBuild/compiladores: "arquivo(1,2): error CS0103: ..." e "MSBUILD : error MSB1009: ...".
    [GeneratedRegex(@"(^|:\s*)(fatal )?error( [A-Z]+\d+)?\s*:")]
    private static partial Regex ErrorRx();

    [GeneratedRegex(@"(https?://)[^/@\s'""]+@")]
    private static partial Regex UrlCredentials();
}
