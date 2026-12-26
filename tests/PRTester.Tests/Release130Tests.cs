using System.Net;
using PRTester.Domain;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release130Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("feature/ABC-123-tela-nova", "ABC-123")]
    [InlineData("hotfix/abc2-7", "ABC2-7")]
    [InlineData("develop", null)]
    public void Acha_a_chave_da_task_no_branch(string branch, string? key) => Assert.Equal(key, IntegrationService.IssueKey(branch));

    [Theory]
    [InlineData("https://github.com/Acme/Demo.git", "acme/demo")]
    [InlineData("git@github.com:acme/demo.git", "acme/demo")]
    [InlineData("https://gitlab.com/acme/demo", null)]
    public void Reconhece_repositorio_do_GitHub(string url, string? slug) => Assert.Equal(slug, IntegrationService.GitHubSlug(url));

    [Theory]
    [InlineData("http://acme.atlassian.net")]
    [InlineData("https://acme.atlassian.net.evil.com")]
    [InlineData("https://evil.com")]
    public void Jira_so_aceita_o_dominio_da_Atlassian(string url) => Assert.Throws<InvalidOperationException>(() => IntegrationService.JiraBase(url));

    [Fact]
    public async Task Token_nao_volta_e_endereco_novo_nao_herda_o_antigo()
    {
        var service = new IntegrationService(new ConfigStore(_tmp));
        await service.SaveAsync(new("gh-secreto", "https://acme.atlassian.net/", "a@b.c", "jira-secreto"), default);
        var saved = await File.ReadAllTextAsync(Path.Combine(_tmp, "integrations.json"));
        Assert.DoesNotContain("secreto", saved);
        Assert.True((await service.SaveAsync(new("", "https://acme.atlassian.net", "a@b.c", ""), default)).HasJiraToken);
        var moved = await service.SaveAsync(new("", "https://outro.atlassian.net", "a@b.c", ""), default);
        Assert.False(moved.HasJiraToken);
        Assert.True(moved.HasGitHubToken);
    }

    [Fact]
    public async Task Comenta_na_PR_e_na_task_nos_enderecos_certos()
    {
        var fake = new Fake();
        var service = new IntegrationService(new ConfigStore(_tmp), new HttpClient(fake));
        await service.SaveAsync(new("gh", "https://acme.atlassian.net", "a@b.c", "jira"), default);

        var pr = await service.FindPullRequestAsync("https://github.com/acme/demo", "feature/ABC-1", default);
        Assert.Equal(7, pr!.Number);
        await service.CommentPullRequestAsync("https://github.com/acme/demo", 7, "ok", default);
        var link = await service.CommentIssueAsync("abc-1", "ok", default);

        Assert.Equal("https://acme.atlassian.net/browse/ABC-1", link);
        Assert.Equal(
        [
            "GET https://api.github.com/repos/acme/demo/pulls?state=open&head=acme%3Afeature%2FABC-1 Bearer",
            "POST https://api.github.com/repos/acme/demo/issues/7/comments Bearer",
            "POST https://acme.atlassian.net/rest/api/2/issue/ABC-1/comment Basic",
        ], fake.Calls);
    }

    [Fact]
    public void Importa_conexoes_sem_repetir()
    {
        const string xml = "<Root><Produto><InstanciaSQL>srv</InstanciaSQL><Banco>db</Banco><UsuarioDB>u</UsuarioDB><SenhaDB>x</SenhaDB></Produto></Root>";
        foreach (var dir in new[] { "Web", "Wpf", Path.Combine("packages", "p") })
        {
            Directory.CreateDirectory(Path.Combine(_tmp, dir));
            File.WriteAllText(Path.Combine(_tmp, dir, "Conexao.xml"), xml);
        }
        var e = Assert.Single(ConexaoImport.List(_tmp));
        Assert.Equal(("srv", "db", "u", "x"), (e.Instancia, e.Banco, e.Usuario, e.Senha));
    }

    [Fact]
    public async Task Cifra_com_a_rotina_do_projeto_e_chave_de_outra_dll()
    {
        var bin = Path.Combine(_tmp, "clone", "bin");
        Directory.CreateDirectory(bin);
        await CompileAsync(bin, "Chaves.dll", "namespace D { public static class C { public const string CHAVE = \"k1\"; } }");
        await CompileAsync(bin, "Cifra.dll", "namespace E { public class Cifra { public string Cifrar(string s) { return Var.key + \":\" + s; } public string Decifrar(string s) { return s; } } public class Var { public static string key; } }");
        var store = new ConfigStore(Path.Combine(_tmp, "data"));
        await store.UpdateAsync(c => c with { Repos = [new RepoConfig("demo", "demo", "https://github.com/acme/demo", Path.Combine(_tmp, "clone"), "")] }, default);
        var service = new CipherService(store, new WorktreeService(store));
        await service.SaveAsync("demo", new("Cifra.dll", "E.Cifra", "Cifrar", "Decifrar", "E.Var.key", "Chaves.dll", "D.C.CHAVE"), default);

        Assert.Equal("k1:sénha \"x\"", await service.EncryptAsync("demo", "sénha \"x\"", default));
    }

    [Theory]
    [InlineData(@"..\x.dll")]
    [InlineData(@"C:\x.dll")]
    [InlineData("x.exe")]
    public void Cifra_so_aceita_nome_de_dll(string library) =>
        Assert.Throws<InvalidOperationException>(() => CipherService.Validate(new(library, "A.B", "E", "D")));

    [Theory]
    [InlineData("public string Encrypt(string s) { return Var.key + \":\" + s; } public string Decrypt(string s) { return s; }", "E.Var.key")]
    [InlineData("public string Encrypt(string s, string key) { return key + \":\" + s; } public string Decrypt(string s, string key) { return s; }", null)]
    public async Task Dll_enviada_e_reconhecida_e_so_precisa_da_chave(string methods, string? keyField)
    {
        var build = Path.Combine(_tmp, "build");
        Directory.CreateDirectory(build);
        await CompileAsync(build, "Cifra.dll", "namespace E { public class Cifra { " + methods + " } public class Var { public static string key; } }");
        var store = new ConfigStore(Path.Combine(_tmp, "data"));
        await store.UpdateAsync(c => c with { Repos = [new RepoConfig("demo", "demo", "https://github.com/acme/demo", Path.Combine(_tmp, "vazio"), "")] }, default);
        var service = new CipherService(store, new WorktreeService(store));

        var found = Assert.Single(await service.UploadAsync("demo", "Cifra.dll", await File.ReadAllBytesAsync(Path.Combine(build, "Cifra.dll")), default));
        Assert.Equal(("E.Cifra", "Encrypt", "Decrypt"), (found.Type, found.EncryptMethod, found.DecryptMethod));
        Assert.Equal(["E.Var.key"], found.KeyFields);

        var config = new CipherConfig("Cifra.dll", found.Type, found.EncryptMethod, found.DecryptMethod, keyField, Key: "chave-secreta");
        await service.SaveAsync("demo", config, default);
        Assert.DoesNotContain("chave-secreta", await File.ReadAllTextAsync(Path.Combine(store.DataRoot, "cipher.json")));
        Assert.Equal("chave-secreta:abc", await service.EncryptAsync("demo", "abc", default));

        await service.SaveAsync("demo", config with { Key = "" }, default); // vazio mantém
        var view = await service.ViewAsync("demo", default);
        Assert.Equal((true, "Cifra.dll", null), (view.HasKey, view.UploadedDll, view.Config!.Key));
        Assert.Equal("chave-secreta:abc", await service.EncryptAsync("demo", "abc", default));

        await service.SaveAsync("demo", null, default);
        Assert.False(Directory.Exists(Path.Combine(store.DataRoot, "cipher", "demo")));
    }

    [Fact]
    public async Task Upload_recusa_arquivo_que_nao_e_dll()
    {
        var service = new CipherService(new ConfigStore(_tmp), new WorktreeService(new ConfigStore(_tmp)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UploadAsync("demo", "x.dll", "texto"u8.ToArray(), default));
    }

    private static async Task CompileAsync(string dir, string name, string code)
    {
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        var source = Path.Combine(dir, name + ".cs");
        await File.WriteAllTextAsync(source, code);
        Assert.Equal(0, await ProcRunner.RunLinesAsync(csc, ["/nologo", "/target:library", $"/out:{Path.Combine(dir, name)}", source], dir, _ => { }, default));
    }

    private sealed class Fake : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add($"{r.Method} {r.RequestUri!.AbsoluteUri} {r.Headers.Authorization!.Scheme}");
            var json = r.Method == HttpMethod.Get ? "[{\"number\":7,\"title\":\"t\",\"html_url\":\"https://github.com/acme/demo/pull/7\"}]" : "{\"html_url\":\"u\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (DirectoryNotFoundException) { } }
}
