using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release110Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Erro_de_compilador_traz_arquivo_linha_projeto_e_e_do_codigo()
    {
        var e = Assert.Single(BuildErrors.Parse([@"  2>C:\w\Web\A.cs(12,5): error CS0103: nome não existe [C:\w\Web\Web.csproj]"], s => s.Replace(@"C:\w\", "")));
        Assert.Equal(("CS0103", "nome não existe", @"Web\A.cs", 12, "Web", false), (e.Code, e.Message, e.File, e.Line, e.Project, e.Machine));
    }

    [Theory]
    [InlineData(@"C:\VS\Microsoft.Common.targets(1,1): error MSB3644: reference assemblies not found", "MSB3644")]
    [InlineData(@"C:\w\Web.csproj : error NU1301: Unable to load the service index", "NU1301")]
    [InlineData("MSBUILD : error MSB4236: SDK not found", "MSB4236")]
    public void Erro_de_ambiente_vem_com_orientacao(string line, string code)
    {
        var e = Assert.Single(BuildErrors.Parse([line], s => s));
        Assert.Equal(code, e.Code);
        Assert.True(e.Machine);
        Assert.NotNull(e.Hint);
    }

    [Fact]
    public void Erros_repetidos_aparecem_uma_vez_e_linha_comum_e_ignorada()
    {
        const string line = "A.cs(1,1): error CS1002: ; esperado";
        Assert.Single(BuildErrors.Parse([line, line, "    0 Error(s)"], s => s));
    }

    [Fact]
    public async Task Historico_guarda_os_ultimos_primeiro_e_limita_o_tamanho()
    {
        var history = new HistoryStore(new ConfigStore(_tmp));
        for (var i = 0; i <= HistoryStore.Max; i++)
            await history.AddAsync(new HistoryEntry(i.ToString(), DateTimeOffset.Now, "demo", "b", "abc", null, ["P"], "subiu", 1, "r"), default);
        var list = await history.ListAsync(default);
        Assert.Equal(HistoryStore.Max, list.Count);
        Assert.Equal(HistoryStore.Max.ToString(), list[0].Id);
    }

    [Fact]
    public async Task Historico_corrompido_nao_derruba()
    {
        Directory.CreateDirectory(_tmp);
        await File.WriteAllTextAsync(Path.Combine(_tmp, "history.json"), "{quebrado");
        Assert.Empty(await new HistoryStore(new ConfigStore(_tmp)).ListAsync(default));
    }

    [Fact]
    public void Etapas_avancam_e_marcam_a_que_falhou()
    {
        var job = new TestJob { Id = "1", RepoId = "demo", Branch = "b", Sha = "a", Projects = ["P"] };
        job.Steps.AddRange([new("fetch", "Atualizar"), new("build", "Compilar"), new("start", "Iniciar")]);
        job.Begin("fetch");
        job.Begin("build");
        job.Close("error");
        Assert.Equal(["done", "error", "todo"], job.Steps.Select(s => s.Status));
    }

    [Fact]
    public void Ferramentas_web_sao_achadas_a_partir_do_MSBuild()
    {
        var msbuild = Path.Combine(_tmp, "MSBuild", "Current", "Bin", "amd64", "MSBuild.exe");
        Assert.Null(RequirementsService.FindWebTargets(msbuild));
        var targets = Path.Combine(_tmp, "MSBuild", "Microsoft", "VisualStudio", "v17.0", "WebApplications", "Microsoft.WebApplication.targets");
        Directory.CreateDirectory(Path.GetDirectoryName(targets)!);
        File.WriteAllText(targets, "x");
        Assert.Equal(targets, RequirementsService.FindWebTargets(msbuild));
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (DirectoryNotFoundException) { } }
}
