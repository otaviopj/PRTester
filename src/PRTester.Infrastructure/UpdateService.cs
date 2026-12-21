using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace PRTester.Infrastructure;

public sealed record UpdateInfo(string Current, string? Latest, bool Available, string? Notes, string? Error);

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
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var notes = doc.RootElement.TryGetProperty("body", out var b) ? b.GetString() : null;
            var avail = Version.TryParse(tag.TrimStart('v'), out var latest) && Version.TryParse(cur, out var now) && latest > now;
            _cache = new(cur, tag.TrimStart('v'), avail, notes, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            _cache = new(cur, null, false, null, "Não foi possível consultar atualizações (sem rede?).");
        }
        _cachedAt = DateTime.UtcNow;
        return _cache;
    }

    /// <summary>Roda o install.ps1 guardado em %LOCALAPPDATA%\PRTester (copiado pelo instalador), esperando este processo sair.</summary>
    public void StartInstaller()
    {
        var script = Path.Combine(store.DataRoot, "install.ps1");
        if (!File.Exists(script)) throw new InvalidOperationException("install.ps1 local não encontrado. Rode o instalador manualmente.");
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Repo", Repo, "-WaitPid", Environment.ProcessId.ToString(), "-Open" },
        };
        Process.Start(psi);
    }
}
