using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace PRTester.Infrastructure;

/// <param name="ReleaseBase">Prefixo da página de release no GitHub; somar a versão (ex.: ...releases/tag/v + 1.0.5) abre o changelog.</param>
public sealed record UpdateInfo(string Current, string? Latest, bool Available, string? Notes, string? Error, string? ReleaseBase = null);

/// <summary>Consulta o último release público no GitHub e dispara o install.ps1 local para atualizar.</summary>
public sealed class UpdateService(ConfigStore store)
{
    private static readonly HttpClient Http = CreateClient();
    private UpdateInfo? _cache;
    private DateTime _cachedAt;

    public static string CurrentVersion =>
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>Repositório "dono/nome" gravado no build (AssemblyMetadata UpdateRepo). Vazio = atualização desligada.</summary>
    public static string Repo =>
        Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value ?? "";

    private static readonly HttpClient NoRedirect = CreateNoRedirectClient();

    private static HttpClient CreateNoRedirectClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PRTester", "1"));
        return c;
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PRTester", "1"));
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public async Task<UpdateInfo> CheckAsync(bool force, CancellationToken ct)
    {
        if (!force && _cache is not null && DateTime.UtcNow - _cachedAt < TimeSpan.FromHours(1)) return _cache;
        var cur = CurrentVersion;
        if (string.IsNullOrWhiteSpace(Repo) || Repo.StartsWith("OWNER", StringComparison.Ordinal))
            return _cache = new(cur, null, false, null, "Repositório de atualização não configurado neste build.");
        var relBase = $"https://github.com/{Repo}/releases/tag/v";
        try
        {
            // /releases/latest redireciona para /releases/tag/vX.Y.Z; nao conta no limite da API do GitHub (60/h por IP).
            using var resp = await NoRedirect.GetAsync($"https://github.com/{Repo}/releases/latest", ct);
            var loc = resp.Headers.Location?.ToString() ?? "";
            var idx = loc.LastIndexOf("/tag/", StringComparison.Ordinal);
            if (idx < 0) throw new HttpRequestException("Nenhum release publicado.");
            var tag = Uri.UnescapeDataString(loc[(idx + 5)..]);
            string? notes = null;
            var avail = Version.TryParse(tag.TrimStart('v'), out var latest) && Version.TryParse(cur, out var now) && latest > now;
            _cache = new(cur, tag.TrimStart('v'), avail, notes, null, relBase);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            _cache = new(cur, null, false, null, "Não foi possível consultar atualizações (sem rede?).", relBase);
        }
        _cachedAt = DateTime.UtcNow;
        return _cache;
    }

    /// <summary>Roda o install.ps1 guardado em %LOCALAPPDATA%\PRTester (copiado pelo instalador), esperando este processo sair.</summary>
    public string StatusFile => Path.Combine(store.DataRoot, "update-status.txt");

    /// <summary>Etapa atual do instalador (escrita por ele em update-status.txt); null se não houver.</summary>
    public string? ReadStatus()
    {
        try { return File.Exists(StatusFile) ? File.ReadAllText(StatusFile).Trim() : null; }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// O app continua de pé enquanto o script baixa (a tela mostra as etapas); o próprio script encerra o agente na hora de trocar os arquivos.
    /// Em falha o script grava "ERRO: ..." e o app segue funcionando.
    /// </summary>
    public void StartInstaller()
    {
        var script = Path.Combine(store.DataRoot, "install.ps1");
        if (!File.Exists(script)) throw new InvalidOperationException("install.ps1 local não encontrado. Rode o instalador manualmente.");
        try { File.Delete(StatusFile); } catch (IOException) { }
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = store.DataRoot,   // não herdar a pasta 'app' (travaria a troca de arquivos)
            ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Repo", Repo, "-StatusFile", StatusFile },
        };
        Process.Start(psi);
    }
}
