using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;

namespace PRTester.Infrastructure;

public sealed record RunningApp(string Project, string Kind, int Pid, string? Url, string? HttpsUrl = null, string? Warning = null, string RepoId = "", string? Service = null);

/// <summary>Sobe os projetos compilados: web via IIS Express (porta livre 51000–51999), WPF direto. Nada de shell livre.</summary>
public sealed class RunService
{
    private readonly ConcurrentDictionary<int, (RunningApp App, Process Proc, string Repo)> _running = new();

    private readonly ConcurrentDictionary<string, RunningApp> _services = new();

    public IReadOnlyList<RunningApp> List() => [.. _running.Values.Where(v => !v.Proc.HasExited).Select(v => v.App with { RepoId = v.Repo }), .. _services.Values];

    public async Task<RunningApp> StartAsync(string repoId, string worktree, ProjectInfo project, Func<Task<string>> targetPath, Action<string> log, CancellationToken ct, DbProfile? profile = null)
    {
        var dir = Path.GetDirectoryName(project.Path)!;
        if (project.Kind == "web" && !project.UsesDotnet)
        {
            ApplyProfile(project.Name, [dir, Path.Combine(dir, "bin")], profile, log);
            return Tag(repoId, await StartWebAsync(project.Name, dir, log, ct));
        }
        var output = await targetPath();
        var outDir = Path.GetDirectoryName(output)!;
        SeedConnection(worktree, outDir, log, required: project.Kind is "desktop" or "service");
        ApplyProfile(project.Name, project.Kind == "web" ? [dir, outDir] : [outDir], profile, log);
        if (!File.Exists(output)) throw new InvalidOperationException($"Saída do build não encontrada: {Path.GetFileName(output)}");
        if (project.Kind == "service") return await StartServiceAsync(repoId, project.Name, output, log, ct);
        return Tag(repoId, project.Kind switch
        {
            "web" => await StartKestrelAsync(project.Name, dir, output, log, ct),
            "desktop" => StartDesktop(project.Name, output),
            _ => await StartConsoleAsync(project, output, log, ct),
        });
    }

    private RunningApp Tag(string repoId, RunningApp app)
    {
        if (_running.TryGetValue(app.Pid, out var v)) _running[app.Pid] = (app with { RepoId = repoId }, v.Proc, repoId);
        return app with { RepoId = repoId };
    }

    private async Task<RunningApp> StartServiceAsync(string repoId, string name, string exe, Action<string> log, CancellationToken ct)
    {
        var service = WindowsServices.NameFor(repoId, name);
        log($"> instalando o serviço temporário {service} (aceite o pedido de administrador)");
        await WindowsServices.InstallAsync(service, exe, ct);
        var app = new RunningApp(name, "service", 0, null, RepoId: repoId, Service: service);
        _services[service] = app;
        return app;
    }
    private static void ApplyProfile(string project, string[] folders, DbProfile? profile, Action<string> log)
    {
        if (profile is null) return;
        var applied = 0;
        foreach (var folder in folders)
            if (ProfileStore.ApplyOverlay(Path.Combine(folder, "Conexao.xml"), profile)) applied++;
        if (applied == 0) throw ProfileNotApplied(project, profile);
        log($"> banco: perfil '{profile.Name}' ({profile.Env})");
    }

    /// <summary>Apps fora do IIS podem ler Conexao.xml do diretório do exe sem versioná-lo: copia a versionada em outro projeto do mesmo branch.</summary>
    private static void SeedConnection(string worktree, string outDir, Action<string> log, bool required)
    {
        var target = Path.Combine(outDir, "Conexao.xml");
        if (!Directory.Exists(outDir) || File.Exists(target)) return;
        string[] skip = ["\\bin\\", "\\obj\\", "\\packages\\", "\\node_modules\\", "\\Conexoes\\"];
        var seed = Directory.EnumerateFiles(worktree, "Conexao.xml", SearchOption.AllDirectories)
            .Where(f => !skip.Any(s => f.Contains(s, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.Length).FirstOrDefault();
        if (seed is not null) { File.Copy(seed, target); log("> Conexao.xml copiada de outro projeto do branch (padrão do branch)"); }
        else if (required) log("! Conexao.xml não encontrada; o app pode pedir configuração.");
    }

    /// <summary>ASP.NET Core: roda a dll compilada em porta livre, só em localhost.</summary>
    private async Task<RunningApp> StartKestrelAsync(string name, string dir, string dll, Action<string> log, CancellationToken ct)
    {
        var url = $"http://localhost:{FreePort(51000, 52000)}/";
        var psi = Dotnet(dll, dir);
        psi.Environment["ASPNETCORE_URLS"] = url.TrimEnd('/');
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        var p = StartLogged(psi, name, log);
        string? warning;
        try { warning = await ProbeAsync(url, p, ct); }
        catch (OperationCanceledException) { p.Kill(true); throw; } // ainda não está na lista: não pode ficar órfão
        if (p.HasExited) throw new InvalidOperationException($"{name} encerrou ao iniciar (código {p.ExitCode}). Veja o log.");
        if (warning is not null) log($"! {name}: {warning}");
        var app = new RunningApp(name, "web", p.Id, url, Warning: warning);
        _running[p.Id] = (app, p, "");
        return app;
    }

    /// <summary>Console e worker: espera alguns segundos; quem termina com código diferente de zero é erro.</summary>
    private async Task<RunningApp> StartConsoleAsync(ProjectInfo project, string output, Action<string> log, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(output)!;
        var psi = output.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? Dotnet(output, dir)
            : new ProcessStartInfo(output) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
        var p = StartLogged(psi, project.Name, log);
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            wait.CancelAfter(TimeSpan.FromSeconds(5));
            try { await p.WaitForExitAsync(wait.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (OperationCanceledException) { p.Kill(true); throw; }
        }
        var exited = p.HasExited;
        var warning = exited && p.ExitCode != 0 ? $"terminou com código {p.ExitCode}" : null;
        var app = new RunningApp(project.Name, exited ? "finished" : project.Kind, p.Id, null, Warning: warning);
        if (!exited) _running[p.Id] = (app, p, "");
        return app;
    }

    private static ProcessStartInfo Dotnet(string dll, string dir)
    {
        var psi = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
        psi.ArgumentList.Add(dll);
        return psi;
    }

    private static Process StartLogged(ProcessStartInfo psi, string name, Action<string> log)
    {
        var p = Process.Start(psi) ?? throw new InvalidOperationException($"{name} não iniciou.");
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) log($"[{name}] {e.Data}"); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) log($"[{name}] {e.Data}"); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        return p;
    }
    private async Task<RunningApp> StartWebAsync(string name, string dir, Action<string> log, CancellationToken ct)
    {
        var iis = new[] { @"C:\Program Files (x86)\IIS Express\iisexpress.exe", @"C:\Program Files\IIS Express\iisexpress.exe" }.FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("IIS Express não encontrado.");
        var port = FreePort(51000, 52000);
        var sslPort = FreePort(44300, 44400, optional: true);
        var psi = new ProcessStartInfo(iis) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
        string? config = sslPort is null ? null : BuildConfig(iis, name, dir, port, sslPort.Value);
        if (config is null)
        {
            psi.ArgumentList.Add($"/path:{dir}");
            psi.ArgumentList.Add($"/port:{port}");
            sslPort = null;
        }
        else
        {
            psi.ArgumentList.Add($"/config:{config}");
            psi.ArgumentList.Add("/site:PRTester");
        }
        psi.ArgumentList.Add("/systray:false");
        var p = Process.Start(psi) ?? throw new InvalidOperationException("IIS Express não iniciou.");
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) log("[iis] " + e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) log("[iis] " + e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();

        var url = $"http://localhost:{port}/";
        string? warning;
        try { warning = await ProbeAsync(url, p, ct); }
        catch (OperationCanceledException) { p.Kill(true); throw; } // ainda não está na lista: não pode ficar órfão
        if (p.HasExited) throw new InvalidOperationException($"IIS Express encerrou (código {p.ExitCode}).");
        if (warning is not null) log($"! {name}: {warning}");
        var app = new RunningApp(name, "web", p.Id, url, sslPort is null ? null : $"https://localhost:{sslPort}/", warning);
        _running[p.Id] = (app, p, "");
        return app;
    }

    private static InvalidOperationException ProfileNotApplied(string project, DbProfile p) => new(
        $"Perfil de banco '{p.Name}' não aplicado em {project}: não há Conexao.xml com <Produto>. O app não foi iniciado para não usar outro banco; desmarque o perfil se o projeto não usa banco.");

    /// <summary>
    /// Espera o app responder. Devolve null se saudável ou o aviso (HTTP 5xx / sem resposta). Redirect só é seguido no mesmo
    /// host e porta; redirect para fora (login externo, https) conta como no ar.
    /// </summary>
    public static async Task<string?> ProbeAsync(string url, Process? proc, CancellationToken ct, TimeSpan? limit = null)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        var start = Stopwatch.StartNew();
        var max = limit ?? TimeSpan.FromSeconds(120);
        var current = new Uri(url);
        var hops = 0;
        while (start.Elapsed < max && proc?.HasExited != true)
        {
            try
            {
                using var r = await http.GetAsync(current, ct);
                var code = (int)r.StatusCode;
                if (code is >= 300 and < 400 && r.Headers.Location is { } loc && hops++ < 5)
                {
                    var next = new Uri(current, loc);
                    if (next.Scheme == current.Scheme && next.Authority == current.Authority) { current = next; continue; }
                }
                return code >= 500 ? $"a página respondeu HTTP {code}" : null;
            }
            catch (HttpRequestException) { await Task.Delay(1000, ct); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        return $"não respondeu em {max.TotalSeconds:0}s";
    }

    /// <summary>Config do IIS Express com site único (http + https na faixa 44300–44399, que usa o certificado de desenvolvimento). Null se não der.</summary>
    private static string? BuildConfig(string iisExe, string name, string dir, int port, int sslPort)
    {
        try
        {
            var template = Path.Combine(Path.GetDirectoryName(iisExe)!, "config", "templates", "PersonalWebServer", "applicationhost.config");
            if (!File.Exists(template)) return null;
            var doc = System.Xml.Linq.XDocument.Load(template);
            var sites = doc.Descendants("sites").First();
            var site = sites.Elements("site").First();
            site.SetAttributeValue("name", "PRTester");
            site.Descendants("virtualDirectory").First().SetAttributeValue("physicalPath", dir);
            var bindings = site.Element("bindings")!;
            bindings.RemoveNodes();
            bindings.Add(new System.Xml.Linq.XElement("binding", new System.Xml.Linq.XAttribute("protocol", "http"), new System.Xml.Linq.XAttribute("bindingInformation", $"*:{port}:localhost")));
            bindings.Add(new System.Xml.Linq.XElement("binding", new System.Xml.Linq.XAttribute("protocol", "https"), new System.Xml.Linq.XAttribute("bindingInformation", $"*:{sslPort}:localhost")));
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PRTester", "iis");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"{port}.config");
            using (var w = System.Xml.XmlWriter.Create(file, new System.Xml.XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) }))
                doc.Save(w);
            return file;
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private RunningApp StartDesktop(string name, string output)
    {
        // Em .NET moderno o TargetPath é a dll; o executável fica ao lado.
        var exe = Path.ChangeExtension(output, ".exe");
        if (!File.Exists(exe)) throw new InvalidOperationException($"Executável não encontrado: {Path.GetFileName(exe)}");
        var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })
            ?? throw new InvalidOperationException("App não iniciou.");
        var app = new RunningApp(name, "desktop", p.Id, null);
        _running[p.Id] = (app, p, "");
        return app;
    }
    /// <summary>Encerra processos (todos ou de um repositório). Serviços pedem administrador: use StopAsync.</summary>
    public void StopAll(string? repoId = null)
    {
        foreach (var (pid, v) in _running)
        {
            if (repoId is not null && v.Repo != repoId) continue;
            try
            {
                if (!v.Proc.HasExited) { v.Proc.Kill(true); v.Proc.WaitForExit(5000); } // espera soltar os arquivos antes do build
            }
            catch (InvalidOperationException) { }
            _running.TryRemove(pid, out _);
        }
    }

    /// <summary>Encerra processos e remove serviços temporários do repositório (ou de todos, inclusive sobras).</summary>
    public async Task StopAsync(string? repoId, CancellationToken ct)
    {
        StopAll(repoId);
        var prefix = repoId is null ? WindowsServices.Prefix : WindowsServices.NameFor(repoId, "");
        var names = WindowsServices.Installed().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        await WindowsServices.RemoveAsync(names, ct);
        foreach (var n in names) _services.TryRemove(n, out _);
    }
    private static int? FreePort(int from, int to, bool optional)
    {
        for (var port = from; port < to; port++)
        {
            try { var l = new TcpListener(System.Net.IPAddress.Loopback, port); l.Start(); l.Stop(); return port; }
            catch (SocketException) { }
        }
        return optional ? null : throw new InvalidOperationException($"Sem porta livre em {from}–{to - 1}.");
    }

    private static int FreePort(int from, int to) => FreePort(from, to, false)!.Value;
}
