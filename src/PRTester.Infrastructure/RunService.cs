using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;

namespace PRTester.Infrastructure;

public sealed record RunningApp(string Project, string Kind, int Pid, string? Url);

/// <summary>Sobe os projetos compilados: web via IIS Express (porta livre 51000–51999), WPF direto. Nada de shell livre.</summary>
public sealed class RunService
{
    private readonly ConcurrentDictionary<int, (RunningApp App, Process Proc)> _running = new();

    public IReadOnlyList<RunningApp> List() => [.. _running.Values.Where(v => !v.Proc.HasExited).Select(v => v.App)];

    public async Task<RunningApp> StartAsync(string worktree, string projectName, string csproj, Action<string> log, CancellationToken ct, DbProfile? profile = null)
    {
        var dir = Path.GetDirectoryName(csproj)!;
        if (File.Exists(Path.Combine(dir, "web.config")))
        {
            if (profile is not null)
            {
                foreach (var f in new[] { Path.Combine(dir, "Conexao.xml"), Path.Combine(dir, "bin", "Conexao.xml") })
                    ProfileStore.ApplyOverlay(f, profile);
                log($"> banco: perfil '{profile.Name}' ({profile.Env})");
            }
            return await StartWebAsync(projectName, dir, log, ct);
        }
        return StartDesktop(worktree, projectName, dir, log, profile);
    }

    private async Task<RunningApp> StartWebAsync(string name, string dir, Action<string> log, CancellationToken ct)
    {
        var iis = new[] { @"C:\Program Files (x86)\IIS Express\iisexpress.exe", @"C:\Program Files\IIS Express\iisexpress.exe" }.FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("IIS Express não encontrado.");
        var port = FreePort();
        var psi = new ProcessStartInfo(iis) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
        psi.ArgumentList.Add($"/path:{dir}");
        psi.ArgumentList.Add($"/port:{port}");
        psi.ArgumentList.Add("/systray:false");
        var p = Process.Start(psi) ?? throw new InvalidOperationException("IIS Express não iniciou.");
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) log("[iis] " + e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) log("[iis] " + e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();

        var url = $"http://localhost:{port}/";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        for (var i = 0; i < 60 && !p.HasExited; i++)
        {
            try { using var _ = await http.GetAsync(url, ct); break; }
            catch (HttpRequestException) { await Task.Delay(1000, ct); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        if (p.HasExited) throw new InvalidOperationException($"IIS Express encerrou (código {p.ExitCode}).");
        var app = new RunningApp(name, "web", p.Id, url);
        _running[p.Id] = (app, p);
        return app;
    }

    private RunningApp StartDesktop(string worktree, string name, string projDir, Action<string> log, DbProfile? profile)
    {
        var exe = Path.Combine(projDir, "bin", "Debug", name + ".exe");
        if (!File.Exists(exe)) throw new InvalidOperationException($"Executável não encontrado: {exe}");
        var outDir = Path.GetDirectoryName(exe)!;
        // Apps desktop podem ler Conexao.xml do diretório do exe sem versioná-lo: copia a versionada em outro projeto do mesmo branch.
        var target = Path.Combine(outDir, "Conexao.xml");
        if (!File.Exists(target))
        {
            string[] skip = ["\\bin\\", "\\obj\\", "\\packages\\", "\\node_modules\\", "\\Conexoes\\"];
            var seed = Directory.EnumerateFiles(worktree, "Conexao.xml", SearchOption.AllDirectories)
                .Where(f => !skip.Any(s => f.Contains(s, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(f => f.Length).FirstOrDefault();
            if (seed is not null) { File.Copy(seed, target); log("> Conexao.xml copiada de outro projeto do branch (padrão do branch)"); }
            else log("! Conexao.xml não encontrada; o app pode pedir configuração.");
        }
        if (profile is not null) { ProfileStore.ApplyOverlay(target, profile); log($"> banco: perfil '{profile.Name}' ({profile.Env})"); }
        var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = outDir })
            ?? throw new InvalidOperationException("App não iniciou.");
        var app = new RunningApp(name, "desktop", p.Id, null);
        _running[p.Id] = (app, p);
        return app;
    }

    public void StopAll()
    {
        foreach (var (_, v) in _running)
            try { if (!v.Proc.HasExited) v.Proc.Kill(true); } catch (InvalidOperationException) { }
        _running.Clear();
    }

    private static int FreePort()
    {
        for (var port = 51000; port < 52000; port++)
        {
            try { var l = new TcpListener(System.Net.IPAddress.Loopback, port); l.Start(); l.Stop(); return port; }
            catch (SocketException) { }
        }
        throw new InvalidOperationException("Sem porta livre em 51000–51999.");
    }
}
