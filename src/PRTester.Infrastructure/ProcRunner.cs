using System.Diagnostics;

namespace PRTester.Infrastructure;

public static class ProcRunner
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>
    /// MSBuild recente e git escrevem UTF-8; ferramentas antigas usam a página OEM. Recebe a linha lida como Latin1
    /// (bytes intactos) e decodifica como UTF-8, caindo para OEM quando não for UTF-8 válido.
    /// </summary>
    public static string Decode(string latin1, System.Text.Encoding oem)
    {
        var bytes = System.Text.Encoding.Latin1.GetBytes(latin1);
        try { return StrictUtf8.GetString(bytes); }
        catch (System.Text.DecoderFallbackException) { return oem.GetString(bytes); }
    }

    /// <summary>Executa um programa (sem shell) e entrega cada linha de stdout/stderr. Retorna o exit code.</summary>
    public static async Task<int> RunLinesAsync(string file, IEnumerable<string> args, string workDir, Action<string> onLine, CancellationToken ct)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.Latin1, StandardErrorEncoding = System.Text.Encoding.Latin1, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{file} não iniciou");
        void Pump(StreamReader r) { string? l; while ((l = r.ReadLine()) is not null) onLine(Decode(l, oem)); }
        var t1 = Task.Run(() => Pump(p.StandardOutput), ct);
        var t2 = Task.Run(() => Pump(p.StandardError), ct);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw; }
        await Task.WhenAll(t1, t2);
        return p.ExitCode;
    }
}
