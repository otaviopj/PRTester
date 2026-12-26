using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PRTester.Infrastructure;

/// <summary>
/// Instala um Windows Service temporário (PRTester_*) para testar, sob LocalService (nunca SYSTEM), e o remove ao parar.
/// Cada operação pede elevação (UAC); o script é fixo e os valores vão entre aspas simples.
/// </summary>
public static partial class WindowsServices
{
    public const string Prefix = "PRTester_";

    public static string NameFor(string repoId, string project) => Prefix + Unsafe().Replace($"{repoId}_{project}", "-");

    private static string Quote(string value) => "'" + value.Replace("'", "''").Replace("\u2019", "\u2019\u2019") + "'";

    private static void Require(string name)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || Unsafe().IsMatch(name)) throw new InvalidOperationException("Nome de serviço inválido.");
    }

    public static string InstallScript(string name, string exe)
    {
        Require(name);
        return $$"""
            $ErrorActionPreference = 'Stop'
            $name = {{Quote(name)}}; $exe = {{Quote(exe)}}
            try {
              if (Get-Service -Name $name -ErrorAction SilentlyContinue) { Stop-Service -Name $name -Force -ErrorAction SilentlyContinue; & sc.exe delete $name | Out-Null; Start-Sleep -Seconds 2 }
              & icacls.exe (Split-Path -Parent $exe) /grant '*S-1-5-19:(OI)(CI)M' /T /Q | Out-Null
              New-Service -Name $name -BinaryPathName ('"' + $exe + '"') -StartupType Manual -DisplayName ($name + ' (teste temporario)') | Out-Null
              & sc.exe config $name obj= 'NT AUTHORITY\LocalService' | Out-Null
              if ($LASTEXITCODE -ne 0) { throw 'conta' }
            } catch { & sc.exe delete $name | Out-Null; exit 2 }
            try {
              Start-Service -Name $name
              Start-Sleep -Seconds 5
              if ((Get-Service -Name $name).Status -ne 'Running') { throw 'parou' }
            } catch { & sc.exe delete $name | Out-Null; exit 3 }
            exit 0
            """;
    }

    public static string RemoveScript(IReadOnlyCollection<string> names)
    {
        foreach (var n in names) Require(n);
        return $$"""
            $failed = 0
            foreach ($name in @({{string.Join(",", names.Select(Quote))}})) {
              Stop-Service -Name $name -Force -ErrorAction SilentlyContinue
              & sc.exe delete $name | Out-Null
              if ($LASTEXITCODE -ne 0 -and (Get-Service -Name $name -ErrorAction SilentlyContinue)) { $failed = 1 }
            }
            exit $failed
            """;
    }

    /// <summary>Serviços temporários que existem na máquina (inclusive sobras de uma sessão anterior).</summary>
    public static IReadOnlyList<string> Installed()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        return key is null ? [] : [.. key.GetSubKeyNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && !Unsafe().IsMatch(n))];
    }

    public static async Task InstallAsync(string name, string exe, CancellationToken ct)
    {
        var code = await RunElevatedAsync(InstallScript(name, exe), ct);
        if (code == 3) throw new InvalidOperationException("O serviço foi instalado mas não ficou em execução (conta LocalService). Veja o Visualizador de Eventos; o serviço temporário foi removido.");
        if (code != 0) throw new InvalidOperationException($"Não foi possível instalar o serviço temporário (código {code}).");
    }

    public static async Task RemoveAsync(IReadOnlyCollection<string> names, CancellationToken ct)
    {
        if (names.Count > 0 && await RunElevatedAsync(RemoveScript(names), ct) != 0)
            throw new InvalidOperationException("Não foi possível remover o serviço temporário. Veja Diagnóstico.");
    }

    private static async Task<int> RunElevatedAsync(string script, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) psi.Verb = "runas";
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell não iniciou.");
            await p.WaitForExitAsync(ct);
            return p.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new InvalidOperationException("Permissão de administrador negada."); }
    }

    [GeneratedRegex(@"[^A-Za-z0-9._-]")]
    private static partial Regex Unsafe();
}
