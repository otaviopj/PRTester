using System.Diagnostics;

namespace PRTester.Infrastructure;

public static class GitCli
{
    public static async Task<string> RunAsync(string repoPath, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = repoPath };
        psi.ArgumentList.Add("-C"); psi.ArgumentList.Add(repoPath);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("git não iniciou");
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)} falhou: {await errTask}");
        return await outTask;
    }

    /// <summary>Roda git sem repo (ex.: clone) e entrega cada linha de progresso do stderr (separado por \r ou \n).</summary>
    public static async Task RunWithProgressAsync(string workDir, Action<string> onProgress, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("git não iniciou");
        _ = p.StandardOutput.ReadToEndAsync(ct);
        var last = "";
        var sb = new System.Text.StringBuilder();
        var buf = new char[1];
        while (await p.StandardError.ReadAsync(buf.AsMemory(), ct) > 0)
        {
            if (buf[0] is '\r' or '\n')
            {
                if (sb.Length == 0) continue;
                last = sb.ToString(); sb.Clear(); onProgress(last);
            }
            else sb.Append(buf[0]);
        }
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {args[0]} falhou: {last}");
    }
}
