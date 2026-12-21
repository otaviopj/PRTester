namespace PRTester.Infrastructure;

public static class MsBuildLocator
{
    private static readonly string VsWhere = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");

    /// <summary>Procura o MSBuild do Visual Studio (necessário para WebForms/WPF net48). vswhere primeiro; senão varre as pastas padrão.</summary>
    public static async Task<string?> FindAsync(CancellationToken ct)
    {
        if (File.Exists(VsWhere))
        {
            string? found = null;
            await ProcRunner.RunLinesAsync(VsWhere,
                ["-products", "*", "-find", @"MSBuild\**\Bin\MSBuild.exe"],
                Path.GetDirectoryName(VsWhere)!, l => { if (found is null && File.Exists(l.Trim())) found = l.Trim(); }, ct);
            if (found is not null) return Prefer64(found);
        }
        var scanned = ScanFolders();
        return scanned is null ? null : Prefer64(scanned);
    }

    /// <summary>Usa o MSBuild de 64 bits (Bin\amd64) quando existir: o de 32 bits estoura memória ao embutir recursos grandes (ex.: .rpt, CS1566 OutOfMemoryException).</summary>
    public static string Prefer64(string msbuild)
    {
        var dir = Path.GetDirectoryName(msbuild);
        if (dir is null || Path.GetFileName(dir).Equals("amd64", StringComparison.OrdinalIgnoreCase)) return msbuild;
        var x64 = Path.Combine(dir, "amd64", "MSBuild.exe");
        return File.Exists(x64) ? x64 : msbuild;
    }

    /// <summary>Fixa VisualStudioVersion pela versão do MSBuild escolhido. Sem isso, a variável herdada do ambiente (ex.: 18.0) faz o import de WebApplications.targets apontar para uma pasta v18.0 inexistente.</summary>
    public static string VsProp(string msbuild)
    {
        var major = System.Diagnostics.FileVersionInfo.GetVersionInfo(msbuild).FileMajorPart;
        return $"/p:VisualStudioVersion={major}.0";
    }

    /// <summary>Varre Program Files (x86) e Program Files; prefere a versão mais nova (2022 > 2019).</summary>
    public static string? ScanFolders()
    {
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
        var editions = new[] { "Community", "Professional", "Enterprise", "BuildTools" };
        return roots
            .Select(r => Path.Combine(r, "Microsoft Visual Studio"))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateDirectories)                 // 2019, 2022, 18...
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
            .SelectMany(year => editions.Select(e => Path.Combine(year, e, "MSBuild", "Current", "Bin", "MSBuild.exe")))
            .FirstOrDefault(File.Exists);
    }
}
