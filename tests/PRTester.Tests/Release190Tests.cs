using System.Net;
using PRTester.Domain;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release190Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task So_aceita_com_tudo_conferido_e_manda_o_commit_testado()
    {
        var origin = Path.Combine(_tmp, "origem");
        Directory.CreateDirectory(origin);
        await Git(origin, "init", "-q", "-b", "develop");
        await Commit(origin, "base.txt");
        await Git(origin, "checkout", "-q", "-b", "feature");
        await Commit(origin, "pr.txt");
        var head = (await Git(origin, "rev-parse", "feature")).Trim();
        var develop = (await Git(origin, "rev-parse", "develop")).Trim();
        var mirror = Path.Combine(_tmp, "data", "repos", "demo.git");
        await RepoService.EnsureMirrorAsync(origin, origin, mirror, default);

        var store = new ConfigStore(Path.Combine(_tmp, "data"));
        var history = new HistoryStore(store);
        var fake = new GitHub(head);
        var github = new IntegrationService(store, new HttpClient(fake));
        await github.SaveAsync(new("gh", null, null, null), default);
        var accept = new AcceptService(new ReviewService(new WorktreeService(store)), github, history);
        var repo = new RepoConfig("demo", "demo", "https://github.com/acme/demo", origin, mirror);
        var entry = new HistoryEntry("1", DateTimeOffset.Now, "demo", "feature", head[..8], "develop", [], "subiu", 1, "", head, develop, true);
        await history.AddAsync(entry, default);

        // Sem "Aprovei o teste" não aceita, e nada é enviado.
        await Assert.ThrowsAsync<InvalidOperationException>(() => accept.AcceptAsync(repo, entry, 7, default));
        Assert.DoesNotContain(fake.Calls, c => c.StartsWith("PUT"));

        entry = entry with { ApprovedAt = DateTimeOffset.Now };
        fake.State = "blocked";
        Assert.False((await accept.CheckAsync(repo, entry, default)).CanAccept);
        fake.State = "clean";
        Assert.True((await accept.CheckAsync(repo, entry, default)).CanAccept);

        Assert.Equal("PR #7 aceita (squash).", await accept.AcceptAsync(repo, entry, 7, default));
        Assert.Contains($"\"sha\":\"{head}\"", fake.MergeBody);
        Assert.Contains("\"merge_method\":\"squash\"", fake.MergeBody);
        Assert.Contains("\"bypass_rules\":false", fake.MergeBody);
        Assert.NotNull((await history.ListAsync(default))[0].AcceptedAt);

        // Destino andou: bloqueia, oferece atualizar o branch.
        await Git(origin, "checkout", "-q", "develop");
        await Commit(origin, "outro.txt");
        var behind = await accept.CheckAsync(repo, entry, default);
        Assert.False(behind.CanAccept);
        Assert.True(behind.CanUpdate);
        Assert.Equal(1, behind.Behind);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_tmp)) return;
        foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_tmp, true);
    }

    private static Task<string> Git(string repo, params string[] args) => GitCli.RunAsync(repo, default, args);

    private static async Task Commit(string repo, string file)
    {
        await File.WriteAllTextAsync(Path.Combine(repo, file), file);
        await Git(repo, "add", file);
        await Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", file);
    }

    private sealed class GitHub(string head) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        public string State { get; set; } = "clean";
        public string MergeBody { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            Calls.Add($"{request.Method} {path}");
            var pr = "{\"number\":7,\"title\":\"t\",\"html_url\":\"u\",\"state\":\"open\",\"draft\":false,\"mergeable_state\":\"" + State + "\",\"head\":{\"ref\":\"feature\",\"sha\":\"" + head + "\"},\"base\":{\"ref\":\"develop\"}}";
            string json;
            if (request.Method == HttpMethod.Put)
            {
                MergeBody = await request.Content!.ReadAsStringAsync(ct);
                json = "{\"status\":\"merged\",\"details\":{\"message\":\"ok\",\"sha\":\"abc\"}}";
            }
            else json = path.Contains("pulls?") ? $"[{pr}]" : pr;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }
}
