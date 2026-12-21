using System.Diagnostics;

namespace PRTester.Infrastructure;

public static class ProcRunner
{
    /// <summary>Executa um programa (sem shell) e entrega cada linha de stdout/stderr. Retorna o exit code.</summary>
    public static async Task<int> RunLinesAsync(string file, IEnumerable<string> args, string workDir, Action<string> onLine, CancellationToken ct)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = oem, StandardErrorEncoding = oem, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{file} não iniciou");
        void Pump(StreamReader r) { string? l; while ((l = r.ReadLine()) is not null) onLine(l); }
        var t1 = Task.Run(() => Pump(p.StandardOutput), ct);
        var t2 = Task.Run(() => Pump(p.StandardError), ct);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw; }
        await Task.WhenAll(t1, t2);
        return p.ExitCode;
    }
}
