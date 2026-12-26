using System.Xml.Linq;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release120Tests
{
    private static string Sdk(string sdk, string props, string items = "") =>
        $"<Project Sdk=\"{sdk}\"><PropertyGroup>{props}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>";

    [Theory]
    [InlineData("Microsoft.NET.Sdk.Web", "<TargetFramework>net10.0</TargetFramework>", "", "web", true)]
    [InlineData("Microsoft.NET.Sdk.Worker", "<TargetFramework>net8.0</TargetFramework>", "", "worker", true)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>net8.0-windows</TargetFramework><UseWPF>true</UseWPF>", "", "desktop", true)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>", "", "console", true)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>netstandard2.0</TargetFramework>", "", "library", true)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>net48</TargetFramework><OutputType>Exe</OutputType>", "", "console", false)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>net10.0</TargetFramework>", "<PackageReference Include=\"xunit\" />", "test", true)]
    [InlineData("Microsoft.NET.Sdk", "<TargetFramework>net8.0-android</TargetFramework><OutputType>Exe</OutputType>", "", "mobile", true)]
    public void Classifica_projetos_SDK(string sdk, string props, string items, string kind, bool usesDotnet)
    {
        var p = ProjectInspector.Classify("src/App/App.csproj", Sdk(sdk, props, items), false);
        Assert.Equal(("App", kind, usesDotnet), (p.Name, p.Kind, p.UsesDotnet));
    }

    [Theory]
    [InlineData("<OutputType>Library</OutputType>", true, "web")]
    [InlineData("<OutputType>WinExe</OutputType>", false, "desktop")]
    [InlineData("<OutputType>Exe</OutputType>", false, "console")]
    [InlineData("<OutputType>Library</OutputType>", false, "library")]
    [InlineData("<ProjectTypeGuids>{3AC096D0-A1C2-E12C-1390-A8335801FDAB};{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}</ProjectTypeGuids>", false, "test")]
    public void Classifica_projetos_NET_Framework(string props, bool webConfig, string kind)
    {
        var xml = $"<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion>{props}</PropertyGroup></Project>";
        var p = ProjectInspector.Classify("A.csproj", xml, webConfig);
        Assert.Equal((kind, false), (p.Kind, p.UsesDotnet));
    }

    [Fact]
    public void Le_contagem_e_falhas_do_TRX()
    {
        var trx = XDocument.Parse("""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Soma" outcome="Passed" />
                <UnitTestResult testName="Divide" outcome="Failed"><Output><ErrorInfo><Message>esperado 2
            veio 3</Message></ErrorInfo></Output></UnitTestResult>
              </Results>
              <ResultSummary outcome="Failed"><Counters total="2" passed="1" failed="1" /></ResultSummary>
            </TestRun>
            """);
        var s = ProjectBuilder.ParseTrx(trx);
        Assert.Equal((2, 1, 1, false), (s.Total, s.Passed, s.Failed, s.Ok));
        Assert.Equal(new TestFailure("Divide", "esperado 2"), Assert.Single(s.Failures));
    }
}
