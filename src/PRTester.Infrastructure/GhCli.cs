using System.Diagnostics;

namespace PRTester.Infrastructure;

/// <summary>GitHub CLI: único caminho oficial para anexar imagem a um comentário (a API REST não tem upload).</summary>
public static class GhCli
{
    /// <summary>gh no PATH ou na pasta padrão (logo após instalar, o PATH do app aberto ainda é o antigo).</summary>
    public static string? Find()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI"));
        return folders.Select(f => Path.Combine(f.Trim('"'), "gh.exe")).FirstOrDefault(File.Exists);
    }

    public static IReadOnlyList<string> CommentArgs(string slug, int number, string bodyFile, IEnumerable<string> images) =>
    [
        "pr", "comment", number.ToString(System.Globalization.CultureInfo.InvariantCulture), "--repo", slug, "--body-file", bodyFile,
        .. images.SelectMany((path, i) => new[] { "--attach", $"{path}#Evidência {i + 1}" }),
    ];

    /// <summary>Roda o gh com o token só na variável de ambiente; devolve a URL do comentário.</summary>
    public static async Task<string> CommentAsync(string gh, string token, IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(gh)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GH_TOKEN"] = token;
        psi.Environment["GH_PROMPT_DISABLED"] = "1";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("gh não iniciou");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new InvalidOperationException("GitHub CLI demorou demais: confira na PR se o comentário saiu."); }
        if (p.ExitCode != 0)
        {
            var error = (await stderr).Trim();
            throw new InvalidOperationException(error.Contains("unknown flag", StringComparison.OrdinalIgnoreCase)
                ? "Atualize o GitHub CLI (winget upgrade --id GitHub.cli): esta versão não anexa arquivos."
                : "GitHub CLI: " + error.Split('\n')[0].Trim());
        }
        return (await stdout).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("https://", StringComparison.Ordinal)) ?? "";
    }
}
