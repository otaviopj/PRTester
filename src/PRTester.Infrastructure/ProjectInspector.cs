using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PRTester.Infrastructure;

/// <summary>Kind: web|desktop|console|worker|service|library|test|mobile (mobile só compila). SdkStyle + Modern decidem entre "dotnet" e o MSBuild do Visual Studio.</summary>
public sealed record ProjectInfo(string Name, string Path, string Kind, bool SdkStyle, bool Modern, string? Framework)
{
    /// <summary>Projeto .NET moderno compila e roda só com o .NET SDK; o resto precisa do MSBuild do Visual Studio.</summary>
    public bool UsesDotnet => SdkStyle && Modern;
}

public static partial class ProjectInspector
{
    private static readonly string[] Skip = ["packages", "node_modules", "bin", "obj"];

    public static ProjectInfo Classify(string path, string xml, bool hasWebConfig)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        XDocument doc;
        try { doc = XDocument.Parse(xml.TrimStart('\uFEFF')); }
        catch (System.Xml.XmlException) { return new(name, path, hasWebConfig ? "web" : "library", false, false, null); }

        var root = doc.Root!;
        var sdk = root.Attribute("Sdk")?.Value ?? root.Elements().FirstOrDefault(e => e.Name.LocalName == "Sdk")?.Attribute("Name")?.Value;
        string? Prop(string n) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == n && !e.HasElements)?.Value.Trim();
        var packages = doc.Descendants().Where(e => e.Name.LocalName is "PackageReference" or "Reference")
            .Select(e => e.Attribute("Include")?.Value ?? "").ToList();

        var frameworks = (Prop("TargetFrameworks") ?? Prop("TargetFramework") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var modern = frameworks.FirstOrDefault(f => ModernTfm().IsMatch(f));
        var framework = modern ?? frameworks.FirstOrDefault() ?? Prop("TargetFrameworkVersion");

        var output = Prop("OutputType");
        var isTest = Prop("IsTestProject") is "true"
            || (Prop("ProjectTypeGuids")?.Contains("3AC096D0", StringComparison.OrdinalIgnoreCase) ?? false)
            || packages.Any(p => TestPackage().IsMatch(p));
        var isWeb = sdk?.Contains("Sdk.Web", StringComparison.OrdinalIgnoreCase) == true
            || (Prop("ProjectTypeGuids")?.Contains("349c5851", StringComparison.OrdinalIgnoreCase) ?? false)
            || (sdk is null && hasWebConfig);

        // Windows Service do .NET Framework: template do VS (ServiceBase é um Compile "Component"), sem WPF.
        // Serviço .NET moderno (worker) roda como console, sem instalar.
        var isService = sdk is null && output is not null && !string.Equals(output, "Library", StringComparison.OrdinalIgnoreCase)
            && packages.Any(p => p.StartsWith("System.ServiceProcess", StringComparison.OrdinalIgnoreCase))
            && !packages.Any(p => p.StartsWith("PresentationFramework", StringComparison.OrdinalIgnoreCase))
            && doc.Descendants().Any(e => e.Name.LocalName == "SubType" && e.Value.Trim() == "Component");
        var kind = framework is not null && MobileTfm().IsMatch(framework) ? "mobile"
            : isTest ? "test"
            : isWeb ? "web"
            : isService ? "service"
            : sdk?.Contains("Sdk.Worker", StringComparison.OrdinalIgnoreCase) == true ? "worker"
            : Prop("UseWPF") is "true" || Prop("UseWindowsForms") is "true" || string.Equals(output, "WinExe", StringComparison.OrdinalIgnoreCase) ? "desktop"
            : string.Equals(output, "Exe", StringComparison.OrdinalIgnoreCase) ? "console"
            : "library";
        return new(name, path, kind, sdk is not null, modern is not null, framework);
    }

    public static ProjectInfo Read(string csproj)
    {
        var dir = Path.GetDirectoryName(csproj)!;
        return Classify(csproj, File.ReadAllText(csproj), File.Exists(Path.Combine(dir, "web.config")));
    }

    /// <summary>Lista os .csproj de um commit direto do espelho, sem precisar de worktree.</summary>
    public static async Task<IReadOnlyList<ProjectInfo>> DiscoverAsync(string mirror, string rev, CancellationToken ct)
    {
        var files = (await GitCli.RunAsync(mirror, ct, "-c", "core.quotepath=off", "ls-tree", "-r", "--name-only", "--end-of-options", rev))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var webConfigDirs = files.Where(f => Path.GetFileName(f).Equals("web.config", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetDirectoryName(f) ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<ProjectInfo>();
        foreach (var f in files.Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                     .Where(f => !f.Split('/').Any(part => Skip.Contains(part, StringComparer.OrdinalIgnoreCase))))
        {
            var xml = await GitCli.RunAsync(mirror, ct, "cat-file", "blob", $"{rev}:{f}");
            list.Add(Classify(f, xml, webConfigDirs.Contains(Path.GetDirectoryName(f) ?? "")));
        }
        return [.. list.OrderBy(p => p.Kind == "library").ThenBy(p => p.Kind == "test").ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    // net5.0+, netcoreapp e netstandard (net48 é escrito sem ponto).
    [GeneratedRegex(@"^(net\d+\.\d|netcoreapp|netstandard)")]
    private static partial Regex ModernTfm();

    [GeneratedRegex(@"-(android|ios|maccatalyst|tizen)", RegexOptions.IgnoreCase)]
    private static partial Regex MobileTfm();

    [GeneratedRegex(@"^(Microsoft\.NET\.Test\.Sdk|xunit|NUnit|MSTest|Microsoft\.VisualStudio\.(QualityTools\.UnitTestFramework|TestPlatform\.TestFramework))", RegexOptions.IgnoreCase)]
    private static partial Regex TestPackage();
}
