using System.Net;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release1100Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));
    private static readonly string Png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 1, 2]);

    [Fact]
    public void So_aceita_imagem_de_verdade_e_o_nome_e_nosso()
    {
        var image = Assert.Single(Attachments.Decode([Png], new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        Assert.Equal(("prtester-20260102-030405-1.png", "image/png"), (image.Name, image.Mime));
        Assert.Throws<InvalidOperationException>(() => Attachments.Decode([Convert.ToBase64String("<svg/>"u8)], DateTimeOffset.Now));
        Assert.Throws<InvalidOperationException>(() => Attachments.Decode(["não é base64"], DateTimeOffset.Now));
        Assert.Throws<InvalidOperationException>(() => Attachments.Decode([Png, Png, Png, Png, Png, Png], DateTimeOffset.Now));
        Assert.Empty(Attachments.Decode(null, DateTimeOffset.Now));
    }

    [Fact]
    public async Task No_Jira_anexa_antes_e_referencia_no_comentario()
    {
        var fake = new Jira();
        var service = new IntegrationService(new ConfigStore(_tmp), new HttpClient(fake));
        await service.SaveAsync(new(null, "https://acme.atlassian.net", "a@b.c", "jira"), default);

        await service.CommentIssueAsync("ABC-1", "ok", default, Attachments.Decode([Png], DateTimeOffset.Now));

        Assert.Equal(["/rest/api/2/issue/ABC-1/attachments no-check", "/rest/api/2/issue/ABC-1/comment "], fake.Calls);
        Assert.Contains("|thumbnail!", fake.Comment);
    }

    [Fact]
    public void Argumentos_do_gh_vao_separados()
    {
        var args = GhCli.CommentArgs("acme/demo", 7, "c.md", ["a.png", "b.png"]);
        Assert.Equal(["pr", "comment", "7", "--repo", "acme/demo", "--body-file", "c.md", "--attach", "a.png#Evidência 1", "--attach", "b.png#Evidência 2"], args);
    }

    public void Dispose() { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); }

    private sealed class Jira : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        public string Comment { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add($"{request.RequestUri!.AbsolutePath} {(request.Headers.TryGetValues("X-Atlassian-Token", out var v) ? v.First() : "")}");
            if (request.RequestUri.AbsolutePath.EndsWith("/comment", StringComparison.Ordinal)) Comment = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        }
    }
}
