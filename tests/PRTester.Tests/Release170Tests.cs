using System.Net;
using PRTester.Domain;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release170Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Lista_PRs_marca_mergeada_e_conta_forks()
    {
        var service = new IntegrationService(new ConfigStore(_tmp), new HttpClient(new Pulls()));
        await service.SaveAsync(new("gh", null, null, null), default);

        var list = await service.ListPullRequestsAsync("https://github.com/acme/demo", default);

        Assert.Equal(1, list.Forks);
        Assert.Equal([(2, "open", true, "feature/b"), (1, "merged", false, "feature/a")], list.Pulls.Select(p => (p.Number, p.State, p.Draft, p.Branch)));
        Assert.All(list.Pulls, p => Assert.Equal("develop", p.Base));
    }

    [Fact]
    public void Ocultos_so_da_lista_e_nunca_todos()
    {
        Assert.Equal(["b"], RepoConfig.KeepOneVisible(["a", "b"], ["b", "sumiu"]));
        Assert.Empty(RepoConfig.KeepOneVisible(["a", "b"], ["a", "b"]));
        Assert.Empty(RepoConfig.KeepOneVisible(["a"], null));
    }

    public void Dispose() { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); }

    private sealed class Pulls : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static string Pr(int n, string state, string branch, string repo, bool draft = false, string merged = "null") =>
                $$$"""{"number":{{{n}}},"state":"{{{state}}}","title":"t","html_url":"u","draft":{{{(draft ? "true" : "false")}}},"user":{"login":"x"},"created_at":"2026-01-0{{{n}}}T00:00:00Z","merged_at":{{{merged}}},"head":{"ref":"{{{branch}}}","sha":"abc","repo":{"full_name":"{{{repo}}}"}},"base":{"ref":"develop"}}""";
            var json = request.RequestUri!.Query.Contains("state=open")
                ? $"[{Pr(3, "open", "x", "outro/demo")},{Pr(2, "open", "feature/b", "Acme/Demo", draft: true)}]"
                : $"[{Pr(1, "closed", "feature/a", "acme/demo", merged: "\"2026-01-05T00:00:00Z\"")}]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
