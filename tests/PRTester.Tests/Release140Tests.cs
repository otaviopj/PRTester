using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release140Tests
{
    private static ProjectInfo Legacy(string refs, string items) => ProjectInspector.Classify("Svc.csproj",
        $"<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup><ItemGroup>{refs}{items}</ItemGroup></Project>", false);

    private const string ServiceRef = "<Reference Include=\"System.ServiceProcess\" />";
    private const string Component = "<Compile Include=\"S.cs\"><SubType>Component</SubType></Compile>";

    [Fact]
    public void Reconhece_Windows_Service_do_NET_Framework() => Assert.Equal("service", Legacy(ServiceRef, Component).Kind);

    [Theory]
    [InlineData(ServiceRef + "<Reference Include=\"PresentationFramework\" />", Component)]
    [InlineData(ServiceRef, "")]
    [InlineData("", Component)]
    public void App_de_janela_nao_vira_servico(string refs, string items) => Assert.Equal("desktop", Legacy(refs, items).Kind);

    [Fact]
    public void Worker_moderno_com_suporte_a_servico_roda_como_console()
    {
        var p = ProjectInspector.Classify("W.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Worker\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.Extensions.Hosting.WindowsServices\" /></ItemGroup></Project>", false);
        Assert.Equal("worker", p.Kind);
    }

    [Fact]
    public void Script_usa_conta_sem_privilegio_e_escapa_o_caminho()
    {
        var name = WindowsServices.NameFor("demo", "Meu Servico'; x");
        Assert.Equal("PRTester_demo_Meu-Servico---x", name);
        var script = WindowsServices.InstallScript(name, @"C:\w\o'k\s.exe");
        Assert.Contains(@"$exe = 'C:\w\o''k\s.exe'", script);
        Assert.Contains(@"NT AUTHORITY\LocalService", script);
        Assert.DoesNotContain("LocalSystem", script);
    }

    [Theory]
    [InlineData("Spooler")]
    [InlineData("PRTester_a b")]
    [InlineData("PRTester_'; x")]
    public void So_mexe_em_servico_do_PRTester(string name) => Assert.Throws<InvalidOperationException>(() => WindowsServices.RemoveScript([name]));

    [Fact]
    public async Task Parar_um_repositorio_sem_nada_rodando_nao_pede_nada()
    {
        var run = new RunService();
        await run.StopAsync("repo-que-nao-existe", default);
        Assert.Empty(run.List());
    }
}
