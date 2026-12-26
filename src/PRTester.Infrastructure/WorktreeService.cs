namespace PRTester.Infrastructure;

/// <summary>1 worktree reutilizável por repo em %LOCALAPPDATA%\PRTester\work\. Trocar de branch mantém bin/obj/packages.</summary>
public sealed class WorktreeService(ConfigStore store)
{
    public const string Marker = ".prtester";

    public string PathFor(string repoId) => Path.Combine(store.DataRoot, "work", repoId);

    public async Task<string> ResolveShaAsync(string mirrorPath, string rev, CancellationToken ct) =>
        (await GitCli.RunAsync(mirrorPath, ct, "rev-parse", "--verify", "--quiet", rev + "^{commit}")).Trim();

    /// <summary>Garante o worktree no commit pedido. Descarta alterações rastreadas; mantém arquivos ignorados (bin/obj).</summary>
    public async Task<string> EnsureAsync(string repoId, string mirrorPath, string sha, CancellationToken ct)
    {
        var path = PathFor(repoId);
        if (!File.Exists(Path.Combine(path, Marker)))
        {
            if (Directory.Exists(path)) throw new InvalidOperationException($"Pasta {path} existe e não é do PRTester; não vou mexer.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await GitCli.RunAsync(mirrorPath, ct, "worktree", "prune");
            await GitCli.RunAsync(mirrorPath, ct, "worktree", "add", "--detach", "--force", path, sha);
            await File.WriteAllTextAsync(Path.Combine(path, Marker), "Gerenciado pelo PRTester. Pode ser apagado pelo app.\n", ct);
            return path;
        }
        await GitCli.RunAsync(path, ct, "reset", "--hard", "--quiet");
        await GitCli.RunAsync(path, ct, "clean", "-fd", "--quiet", "-e", Marker);
        await GitCli.RunAsync(path, ct, "checkout", "--detach", "--force", "--quiet", sha);
        return path;
    }

    /// <summary>
    /// Apaga Conexao.xml de qualquer pasta bin: é ignorado pelo git, então reset/clean não removem e o perfil de banco
    /// do teste anterior (inclusive Produção) seria reaproveitado. O build ou o RunService recria.
    /// </summary>
    public void PurgeRuntimeConfig(string repoId)
    {
        var path = PathFor(repoId);
        if (!File.Exists(Path.Combine(path, Marker))) return;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var f in Directory.EnumerateFiles(path, "Conexao.xml", options).ToList())
        {
            var parts = Path.GetRelativePath(path, f).Split(Path.DirectorySeparatorChar);
            if (!parts.Contains("bin", StringComparer.OrdinalIgnoreCase)) continue;
            File.SetAttributes(f, FileAttributes.Normal);
            File.Delete(f);
        }
    }

    /// <summary>Remove worktree efêmero (só com marcador). Apaga a pasta mesmo se o git falhar.</summary>
    public async Task RemoveAsync(string repoId, string mirrorPath, CancellationToken ct)
    {
        var path = PathFor(repoId);
        if (!File.Exists(Path.Combine(path, Marker))) return;
        try { await GitCli.RunAsync(mirrorPath, ct, "worktree", "remove", "--force", path); }
        catch (InvalidOperationException) { }
        if (Directory.Exists(path)) Directory.Delete(path, true);
        await GitCli.RunAsync(mirrorPath, ct, "worktree", "prune");
    }

    /// <summary>Acha o .csproj pelo nome, ignorando packages/node_modules/bin/obj.</summary>
    public static string? FindProject(string worktree, string name)
    {
        var skip = new[] { "\\packages\\", "\\node_modules\\", "\\bin\\", "\\obj\\" };
        return Directory.EnumerateFiles(worktree, name + ".csproj", SearchOption.AllDirectories)
            .FirstOrDefault(f => !skip.Any(s => f.Contains(s, StringComparison.OrdinalIgnoreCase)));
    }
}
