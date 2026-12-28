using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

/// <summary>Tokens protegidos com DPAPI; nunca voltam para a tela nem entram no backup.</summary>
public sealed record IntegrationSettings(string? GitHubToken = null, string? JiraUrl = null, string? JiraEmail = null, string? JiraToken = null);
public sealed record IntegrationView(bool HasGitHubToken, string? JiraUrl, string? JiraEmail, bool HasJiraToken);
public sealed record IntegrationInput(string? GitHubToken, string? JiraUrl, string? JiraEmail, string? JiraToken);
public sealed record PullRequest(int Number, string Title, string Url);
/// <summary>PR individual, com o que o GitHub diz sobre o merge.</summary>
public sealed record PullDetail(int Number, string Title, string Url, string Branch, string Base, string HeadSha, bool Open, bool Draft, string MergeableState);
/// <summary>PR da lista. State: "open", "closed" ou "merged". Conflict = null quando não foi simulado.</summary>
public sealed record PullInfo(int Number, string Title, string Url, string Author, bool Draft, string State, DateTimeOffset CreatedAt, string Branch, string Base, string HeadSha, bool? Conflict = null);
/// <summary>Forks = PRs abertas vindas de outro repositório (o branch não existe no espelho).</summary>
public sealed record PullList(IReadOnlyList<PullInfo> Pulls, int Forks);

/// <summary>Comenta o relatório na PR (github.com) e na task (Jira Cloud). Só envia quando o usuário manda.</summary>
public sealed partial class IntegrationService(ConfigStore store, HttpClient? client = null)
{
    private readonly HttpClient _http = client ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private string FilePath => Path.Combine(store.DataRoot, "integrations.json");

    private async Task<IntegrationSettings> LoadAsync(CancellationToken ct) =>
        File.Exists(FilePath) ? JsonSerializer.Deserialize<IntegrationSettings>(await File.ReadAllTextAsync(FilePath, ct)) ?? new() : new();

    public async Task<IntegrationView> ViewAsync(CancellationToken ct) => View(await LoadAsync(ct));

    private static IntegrationView View(IntegrationSettings s) => new(s.GitHubToken is not null, s.JiraUrl, s.JiraEmail, s.JiraToken is not null);

    public async Task<IntegrationView> SaveAsync(IntegrationInput i, CancellationToken ct)
    {
        var old = await LoadAsync(ct);
        var url = string.IsNullOrWhiteSpace(i.JiraUrl) ? null : JiraBase(i.JiraUrl);
        // Endereço novo não herda o token antigo: ele não pode ser enviado a outro site.
        var jiraToken = !string.IsNullOrEmpty(i.JiraToken) ? ProfileStore.Protect(i.JiraToken.Trim()) : url == old.JiraUrl ? old.JiraToken : null;
        var next = new IntegrationSettings(
            string.IsNullOrEmpty(i.GitHubToken) ? old.GitHubToken : ProfileStore.Protect(i.GitHubToken.Trim()),
            url, string.IsNullOrWhiteSpace(i.JiraEmail) ? null : i.JiraEmail.Trim(), jiraToken);
        Directory.CreateDirectory(store.DataRoot);
        await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(next), ct);
        return View(next);
    }

    public void Clear() { if (File.Exists(FilePath)) File.Delete(FilePath); }

    public static string JiraBase(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith(".atlassian.net", StringComparison.OrdinalIgnoreCase)
            ? $"https://{u.Host}" : throw new InvalidOperationException("Use o endereço do Jira Cloud: https://suaempresa.atlassian.net");

    /// <summary>Chave da task no nome do branch (ex.: feature/ABC-123-texto).</summary>
    public static string? IssueKey(string branch) => Key().Match(branch) is { Success: true } m ? m.Value.ToUpperInvariant() : null;

    /// <summary>"dono/repo" para URLs do github.com; null para outros servidores.</summary>
    public static string? GitHubSlug(string url)
    {
        var parts = RepoUrl.Normalize(url).Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 4 && parts[0] == "https:" && parts[1] == "github.com" ? $"{parts[2]}/{parts[3]}" : null;
    }

    public async Task<PullRequest?> FindPullRequestAsync(string repoUrl, string branch, CancellationToken ct, string? baseBranch = null)
    {
        if (GitHubSlug(repoUrl) is not { } slug) return null;
        var owner = slug.Split('/')[0];
        using var doc = await SendAsync(await GitHubAsync(HttpMethod.Get, $"repos/{slug}/pulls?state=open&head={Uri.EscapeDataString($"{owner}:{branch}")}" + (baseBranch is null ? "" : $"&base={Uri.EscapeDataString(baseBranch)}"), null, ct), "GitHub", ct);
        var first = doc.RootElement.EnumerateArray().FirstOrDefault();
        return first.ValueKind == JsonValueKind.Object
            ? new(first.GetProperty("number").GetInt32(), first.GetProperty("title").GetString() ?? "", first.GetProperty("html_url").GetString() ?? "")
            : null;
    }

    /// <summary>PRs abertas (mais novas primeiro) e as fechadas mexidas por último (até 300).</summary>
    public async Task<PullList> ListPullRequestsAsync(string repoUrl, CancellationToken ct)
    {
        var slug = GitHubSlug(repoUrl) ?? throw new InvalidOperationException("Repositório não está no github.com.");
        var pulls = new List<PullInfo>();
        var forks = 0;
        foreach (var (query, pages) in new[] { ("state=open&sort=created", 5), ("state=closed&sort=updated", 3) })
            for (var page = 1; page <= pages; page++)
            {
                using var doc = await SendAsync(await GitHubAsync(HttpMethod.Get, $"repos/{slug}/pulls?{query}&direction=desc&per_page=100&page={page}", null, ct), "GitHub", ct);
                foreach (var p in doc.RootElement.EnumerateArray())
                {
                    var open = Text(p, "state") == "open";
                    var head = p.GetProperty("head");
                    var sameRepo = head.TryGetProperty("repo", out var repo) && repo.ValueKind == JsonValueKind.Object
                        && string.Equals(Text(repo, "full_name"), slug, StringComparison.OrdinalIgnoreCase);
                    if (!sameRepo) { if (open) forks++; continue; }
                    pulls.Add(new PullInfo(
                        p.GetProperty("number").GetInt32(), Text(p, "title"), Text(p, "html_url"),
                        p.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object ? Text(user, "login") : "?",
                        p.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True,
                        open ? "open" : Text(p, "merged_at").Length > 0 ? "merged" : "closed",
                        p.GetProperty("created_at").GetDateTimeOffset(),
                        Text(head, "ref"), Text(p.GetProperty("base"), "ref"), Text(head, "sha")));
                }
                if (doc.RootElement.GetArrayLength() < 100) break;
            }
        return new PullList(pulls, forks);
    }

    public async Task<PullDetail> GetPullRequestAsync(string repoUrl, int number, CancellationToken ct)
    {
        var slug = GitHubSlug(repoUrl) ?? throw new InvalidOperationException("Repositório não está no github.com.");
        for (var attempt = 1; ; attempt++)
        {
            using var doc = await SendAsync(await GitHubAsync(HttpMethod.Get, $"repos/{slug}/pulls/{number}", null, ct), "GitHub", ct);
            var p = doc.RootElement;
            var state = Text(p, "mergeable_state");
            // O GitHub calcula o merge em segundo plano: a primeira resposta pode vir "unknown".
            if (state is "" or "unknown" && attempt < 4) { await Task.Delay(1000, ct); continue; }
            var head = p.GetProperty("head");
            return new(number, Text(p, "title"), Text(p, "html_url"), Text(head, "ref"), Text(p.GetProperty("base"), "ref"), Text(head, "sha"),
                Text(p, "state") == "open", p.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True, state);
        }
    }

    public async Task UpdateBranchAsync(string repoUrl, int number, string expectedHead, CancellationToken ct)
    {
        var slug = GitHubSlug(repoUrl) ?? throw new InvalidOperationException("Repositório não está no github.com.");
        using var doc = await SendAsync(await GitHubAsync(HttpMethod.Put, $"repos/{slug}/pulls/{number}/update-branch", new { expected_head_sha = expectedHead }, ct), "GitHub", ct);
    }

    /// <summary>Squash pela API assíncrona, sem furar regras de proteção. Só entra se o branch ainda estiver em <paramref name="sha"/>.</summary>
    public async Task<string> SquashMergeAsync(string repoUrl, int number, string sha, string title, CancellationToken ct, int pollMs = 1000)
    {
        var slug = GitHubSlug(repoUrl) ?? throw new InvalidOperationException("Repositório não está no github.com.");
        var body = new { sha, commit_title = title, merge_method = "squash", merge_action = "direct_merge", bypass_rules = false };
        var doc = await SendAsync(await GitHubAsync(HttpMethod.Put, $"repos/{slug}/pulls/{number}/merge-async", body, ct), "GitHub", ct);
        try
        {
            var uuid = doc.RootElement.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object ? Text(d, "uuid") : "";
            for (var i = 0; Text(doc.RootElement, "status") == "pending" && uuid.Length > 0 && i < 60; i++)
            {
                await Task.Delay(pollMs, ct);
                doc.Dispose();
                doc = await SendAsync(await GitHubAsync(HttpMethod.Get, $"repos/{slug}/pulls/{number}/merge-async/{Uri.EscapeDataString(uuid)}", null, ct), "GitHub", ct);
            }
            var message = doc.RootElement.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object ? Text(details, "message") : "";
            return Text(doc.RootElement, "status") switch
            {
                "merged" => $"PR #{number} aceita (squash).",
                "pending" => throw new InvalidOperationException("O GitHub ainda está processando o merge: confira a PR no GitHub."),
                _ => throw new InvalidOperationException("O GitHub não fez o merge. " + message),
            };
        }
        finally { doc.Dispose(); }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    public async Task<string> CommentPullRequestAsync(string repoUrl, int number, string body, CancellationToken ct, IReadOnlyList<ImageFile>? images = null)
    {
        var slug = GitHubSlug(repoUrl) ?? throw new InvalidOperationException("Repositório não está no github.com.");
        if (images is { Count: > 0 }) return await CommentWithGhAsync(slug, number, body, images, ct);
        using var doc = await SendAsync(await GitHubAsync(HttpMethod.Post, $"repos/{slug}/issues/{number}/comments", new { body }, ct), "GitHub", ct);
        return doc.RootElement.GetProperty("html_url").GetString() ?? "";
    }

    /// <summary>Arquivos temporários só enquanto o gh envia.</summary>
    private async Task<string> CommentWithGhAsync(string slug, int number, string body, IReadOnlyList<ImageFile> images, CancellationToken ct)
    {
        var gh = GhCli.Find() ?? throw new InvalidOperationException("Para anexar imagem na PR instale o GitHub CLI (winget install --id GitHub.cli -e) ou remova as imagens.");
        var s = await LoadAsync(ct);
        if (s.GitHubToken is null) throw new InvalidOperationException("Configure o token do GitHub em Ajustes.");
        var dir = Path.Combine(store.DataRoot, "tmp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bodyFile = Path.Combine(dir, "comentario.md");
            await File.WriteAllTextAsync(bodyFile, body, ct);
            var paths = new List<string>();
            foreach (var image in images)
            {
                paths.Add(Path.Combine(dir, image.Name));
                await File.WriteAllBytesAsync(paths[^1], image.Bytes, ct);
            }
            return await GhCli.CommentAsync(gh, ProfileStore.Unprotect(s.GitHubToken), GhCli.CommentArgs(slug, number, bodyFile, paths), ct);
        }
        finally { Directory.Delete(dir, true); }
    }

    public async Task<string> CommentIssueAsync(string key, string body, CancellationToken ct, IReadOnlyList<ImageFile>? images = null)
    {
        if (!Key().IsMatch(key)) throw new InvalidOperationException("Chave de task inválida.");
        var s = await LoadAsync(ct);
        if (s.JiraUrl is null || s.JiraEmail is null || s.JiraToken is null) throw new InvalidOperationException("Configure o Jira em Ajustes (endereço, e-mail e token).");
        var auth = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.JiraEmail}:{ProfileStore.Unprotect(s.JiraToken)}")));
        var issue = $"{JiraBase(s.JiraUrl)}/rest/api/2/issue/{key.ToUpperInvariant()}";
        foreach (var image in images ?? [])
        {
            var file = new ByteArrayContent(image.Bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(image.Mime);
            using var upload = new HttpRequestMessage(HttpMethod.Post, issue + "/attachments") { Content = new MultipartFormDataContent { { file, "file", image.Name } } };
            upload.Headers.Authorization = auth;
            upload.Headers.Add("X-Atlassian-Token", "no-check");
            using var sent = await SendAsync(upload, "Jira", ct);
        }
        if (images is { Count: > 0 }) body += "\n\n" + string.Join("\n", images.Select(i => $"!{i.Name}|thumbnail!"));
        using var req = new HttpRequestMessage(HttpMethod.Post, issue + "/comment") { Content = JsonContent.Create(new { body }) };
        req.Headers.Authorization = auth;
        using var doc = await SendAsync(req, "Jira", ct);
        return $"{s.JiraUrl}/browse/{key.ToUpperInvariant()}";
    }

    private async Task<HttpRequestMessage> GitHubAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var s = await LoadAsync(ct);
        if (s.GitHubToken is null) throw new InvalidOperationException("Configure o token do GitHub em Ajustes.");
        var req = new HttpRequestMessage(method, "https://api.github.com/" + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ProfileStore.Unprotect(s.GitHubToken));
        req.Headers.UserAgent.ParseAdd("PRTester");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage req, string service, CancellationToken ct)
    {
        try
        {
            using var res = await _http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException((int)res.StatusCode switch
                {
                    401 => $"{service}: token recusado.",
                    403 => $"{service}: token sem permissão para isso.",
                    404 => $"{service}: não encontrado (confira o acesso do token).",
                    var code => $"{service} respondeu HTTP {code}. {await ErrorMessageAsync(res, ct)}".TrimEnd(),
                });
            return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        }
        catch (HttpRequestException e) { throw new InvalidOperationException($"{service} sem acesso: {e.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"{service} não respondeu a tempo."); }
    }

    private static async Task<string> ErrorMessageAsync(HttpResponseMessage res, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? Text(doc.RootElement, "message") : "";
        }
        catch (JsonException) { return ""; }
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Za-z][A-Za-z0-9]{1,9}-\d+(?!\d)")]
    private static partial Regex Key();
}
