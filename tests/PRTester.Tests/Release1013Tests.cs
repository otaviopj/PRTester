using System.Net;
using System.Net.Sockets;
using System.Text;
using PRTester.Domain;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release1013Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Purge_apaga_so_Conexao_xml_de_pastas_bin_do_worktree()
    {
        var worktrees = new WorktreeService(new ConfigStore(_tmp));
        var wt = worktrees.PathFor("demo");
        var bin = Write(wt, "Web", "bin", "Conexao.xml");
        var debug = Write(wt, "Wpf", "bin", "Debug", "conexao.XML");
        var source = Write(wt, "Web", "Conexao.xml");
        Write(wt, WorktreeService.Marker);

        worktrees.PurgeRuntimeConfig("demo");

        Assert.False(File.Exists(bin));
        Assert.False(File.Exists(debug));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void Purge_ignora_pasta_sem_marcador()
    {
        var worktrees = new WorktreeService(new ConfigStore(_tmp));
        var bin = Write(worktrees.PathFor("demo"), "bin", "Conexao.xml");
        worktrees.PurgeRuntimeConfig("demo");
        Assert.True(File.Exists(bin));
    }

    [Fact]
    public void Overlay_informa_quando_nao_aplicou()
    {
        var profile = new DbProfile("1", "Teste", "Teste", "i", "b", "u", ProfileStore.Protect("s"));
        Assert.False(ProfileStore.ApplyOverlay(Path.Combine(_tmp, "nao-existe.xml"), profile));
        var semProduto = Write(_tmp, "Conexao.xml");
        File.WriteAllText(semProduto, "<Outro/>");
        Assert.False(ProfileStore.ApplyOverlay(semProduto, profile));
    }

    [Fact]
    public void Repos_homonimos_recebem_ids_diferentes_e_o_mesmo_repo_mantem_o_seu()
    {
        RepoConfig[] existing = [new("api", "api", "https://github.com/orga/api.git", "", "")];
        Assert.Equal("api", RepoUrl.IdFor("git@github.com:OrgA/Api.git", existing));
        Assert.Equal("orgb-api", RepoUrl.IdFor("https://github.com/orgb/api", existing));
    }

    [Fact]
    public void Relatorio_de_falha_traz_o_erro_sem_caminho_local_nem_credencial()
    {
        var wt = Path.Combine(_tmp, "work", "demo");
        var job = new TestJob { Id = "1", RepoId = "demo", Branch = "feature/x", Sha = new string('a', 40), Projects = ["Demo"] };
        job.Results["Demo"] = "error";
        var line = Path.Combine(wt, "Demo", "A.cs") + "(1,2): error CS0103: nome não existe";
        Assert.True(TestReport.IsError(line));
        Assert.False(TestReport.IsError("    0 Error(s)"));
        job.Errors.Add(line);
        job.FetchWarning = "falhou em https://user:token@github.com/acme/demo";

        var report = TestReport.Build(job, "Build falhou em Demo.", _tmp);

        Assert.Contains("FALHOU", report);
        Assert.Contains("CS0103", report);
        Assert.DoesNotContain(_tmp, report);
        Assert.DoesNotContain("token", report);
    }

    [Theory]
    [InlineData("200 OK", null)]
    [InlineData("401 Unauthorized", null)]
    [InlineData("500 Internal Server Error", "a página respondeu HTTP 500")]
    public async Task Probe_so_aceita_resposta_sem_erro_de_servidor(string status, string? expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        });

        Assert.Equal(expected, await RunService.ProbeAsync(url, null, default, TimeSpan.FromSeconds(10)));
        await server;
    }

    [Fact]
    public void Saida_de_processo_decodifica_UTF8_e_cai_para_OEM()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var oem = Encoding.GetEncoding(850);
        Assert.Equal("não", ProcRunner.Decode(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("não")), oem));
        Assert.Equal("não", ProcRunner.Decode(Encoding.Latin1.GetString(oem.GetBytes("não")), oem));
    }

    private static string Write(params string[] parts)
    {
        var path = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (DirectoryNotFoundException) { } }
}
