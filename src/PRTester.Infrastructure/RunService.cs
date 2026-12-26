using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;

namespace PRTester.Infrastructure;

public sealed record RunningApp(string Project, string Kind, int Pid, string? Url, string? HttpsUrl = null, string? Warning = null);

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
                var applied = 0;
                foreach (var f in new[] { Path.Combine(dir, "Conexao.xml"), Path.Combine(dir, "bin", "Conexao.xml") })
                    if (ProfileStore.ApplyOverlay(f, profile)) applied++;
                if (applied == 0) throw ProfileNotApplied(projectName, profile);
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
        var warning = await ProbeAsync(url, p, ct);
        if (p.HasExited) throw new InvalidOperationException($"IIS Express encerrou (código {p.ExitCode}).");
        if (warning is not null) log($"! {name}: {warning}");
        var app = new RunningApp(name, "web", p.Id, url, sslPort is null ? null : $"https://localhost:{sslPort}/", warning);
        _running[p.Id] = (app, p);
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
        if (profile is not null)
        {
            if (!ProfileStore.ApplyOverlay(target, profile)) throw ProfileNotApplied(name, profile);
            log($"> banco: perfil '{profile.Name}' ({profile.Env})");
        }
        var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = outDir })
            ?? throw new InvalidOperationException("App não iniciou.");
        var app = new RunningApp(name, "desktop", p.Id, null);
        _running[p.Id] = (app, p);
        return app;
    }

    public void StopAll()
    {
        foreach (var (_, v) in _running)
            try
            {
                if (!v.Proc.HasExited) { v.Proc.Kill(true); v.Proc.WaitForExit(5000); } // espera soltar os arquivos antes do build
            }
            catch (InvalidOperationException) { }
        _running.Clear();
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
