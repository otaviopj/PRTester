namespace PRTester.Infrastructure;

/// <summary>Item do diagnóstico. <c>Command</c> é para o usuário copiar e rodar: o PRTester não instala nada sozinho.</summary>
public sealed record Requirement(string Name, string Purpose, bool Ok, bool Required, string? Detail, string? Url, string? Command);

/// <summary>Confere o que a máquina precisa para compilar e rodar os projetos, com link de download do que faltar.</summary>
public sealed class RequirementsService(ConfigStore store)
{
    public const string BuildToolsCommand =
        "winget install --id Microsoft.VisualStudio.2022.BuildTools -e --override \"--add Microsoft.VisualStudio.Workload.WebBuildTools --add Microsoft.VisualStudio.Workload.ManagedDesktopBuildTools --includeRecommended --passive\"";
    public const string BuildToolsUrl = "https://visualstudio.microsoft.com/downloads/";
    public const string DevPackCommand = "winget install --id Microsoft.DotNet.Framework.DeveloperPack_4 -e";
    public const string DevPackUrl = "https://dotnet.microsoft.com/download/dotnet-framework";
    public const string SdkCommand = "winget install --id Microsoft.DotNet.SDK.10 -e";
    public const string SdkUrl = "https://dotnet.microsoft.com/download/dotnet";

    public async Task<IReadOnlyList<Requirement>> CheckAsync(CancellationToken ct)
    {
        var git = await FirstLineAsync("git", ["--version"], ct);
        var msbuild = await MsBuildLocator.FindAsync(ct);
        var sdk = await FirstLineAsync("dotnet", ["--version"], ct);
        var iis = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "IIS Express", "iisexpress.exe")).FirstOrDefault(File.Exists);
        var refs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Reference Assemblies", "Microsoft", "Framework", ".NETFramework");
        var frameworks = Directory.Exists(refs)
            ? Directory.EnumerateDirectories(refs, "v4.*").Where(d => File.Exists(Path.Combine(d, "mscorlib.dll"))).Select(Path.GetFileName).Order().ToList()
            : [];
        var gh = GhCli.Find() is { } ghPath ? await FirstLineAsync(ghPath, ["--version"], ct) : null;
        var web = msbuild is null ? null : FindWebTargets(msbuild);
        var free = FreeGb(store.DataRoot);

        return
        [
            new("Git", "Baixar e comparar branches", git is not null, true, git, "https://git-scm.com/download/win", "winget install --id Git.Git -e"),
            new("MSBuild (Visual Studio ou Build Tools)", "Compilar projetos .NET Framework", msbuild is not null, true, msbuild, BuildToolsUrl, BuildToolsCommand),
            new("Ferramentas de build web", "Compilar ASP.NET (.NET Framework)", web is not null, false, web is null ? "Workload \"ASP.NET e desenvolvimento Web\" ausente" : null, BuildToolsUrl, BuildToolsCommand),
            new(".NET Framework Developer Pack", "Referências para compilar net4x", frameworks.Count > 0, false, frameworks.Count > 0 ? string.Join(", ", frameworks) : null, DevPackUrl, DevPackCommand),
            new("IIS Express", "Subir projetos web", iis is not null, false, iis, "https://www.microsoft.com/download/details.aspx?id=48264", null),
            new(".NET SDK", "Projetos .NET modernos", sdk is not null, false, sdk, SdkUrl, SdkCommand),
            new("GitHub CLI", "Anexar imagem em comentário de PR (opcional)", gh is not null, false, gh, "https://cli.github.com", "winget install --id GitHub.cli -e"),
            new("Espaço em disco", "Clone e pasta de build (~5 GB)", free is null or >= 5, false, free is null ? null : $"{free:0.0} GB livres", null, null),
        ];
    }

    /// <summary>Procura Microsoft.WebApplication.targets a partir da pasta MSBuild que contém o executável.</summary>
    public static string? FindWebTargets(string msbuild)
    {
        for (var d = new FileInfo(msbuild).Directory; d is not null; d = d.Parent)
        {
            if (!d.Name.Equals("MSBuild", StringComparison.OrdinalIgnoreCase)) continue;
            var vs = Path.Combine(d.FullName, "Microsoft", "VisualStudio");
            return Directory.Exists(vs)
                ? Directory.EnumerateDirectories(vs).Select(v => Path.Combine(v, "WebApplications", "Microsoft.WebApplication.targets")).FirstOrDefault(File.Exists)
                : null;
        }
        return null;
    }

    private static async Task<string?> FirstLineAsync(string file, string[] args, CancellationToken ct)
    {
        string? first = null;
        try
        {
            var code = await ProcRunner.RunLinesAsync(file, args, AppContext.BaseDirectory, l => first ??= l.Trim(), ct);
            return code == 0 ? first : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; } // não instalado / fora do PATH
    }

    private static double? FreeGb(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace / 1024d / 1024d / 1024d; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }
}
