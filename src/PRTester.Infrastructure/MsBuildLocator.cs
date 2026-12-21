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
            if (found is not null) return found;
        }
        return ScanFolders();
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
