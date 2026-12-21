namespace PRTester.Infrastructure;

public sealed record StorageItem(string Name, string Path, long Bytes, bool Managed);

/// <summary>Uso de disco do PRTester e limpeza segura (R4): só pastas com marcador .prtester e nunca com app rodando.</summary>
public sealed class StorageService(ConfigStore store, RunService runner, WorktreeService worktrees)
{
    public IReadOnlyList<StorageItem> List()
    {
        var work = Path.Combine(store.DataRoot, "work");
        var items = new List<StorageItem>();
        foreach (var root in new[] { work, Path.Combine(store.DataRoot, "repos") })
            if (Directory.Exists(root))
                foreach (var d in Directory.EnumerateDirectories(root))
                    items.Add(new(Path.GetFileName(d), d, SizeOf(d), File.Exists(Path.Combine(d, WorktreeService.Marker)) || root.EndsWith("repos")));
        return items;
    }

    /// <summary>Apaga bin/obj dos worktrees (mantém fontes e packages): libera espaço sem refazer clone/restore.</summary>
    public long CleanBuildOutputs()
    {
        EnsureIdle();
        long freed = 0;
        var work = Path.Combine(store.DataRoot, "work");
        if (!Directory.Exists(work)) return 0;
        foreach (var wt in Directory.EnumerateDirectories(work).Where(d => File.Exists(Path.Combine(d, WorktreeService.Marker))))
            foreach (var dir in Directory.EnumerateDirectories(wt, "*", SearchOption.AllDirectories)
                .Where(d => Path.GetFileName(d) is "bin" or "obj" && !d.Contains("\\packages\\", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (!Directory.Exists(dir)) continue; // já removido junto do pai
                freed += SizeOf(dir);
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        return freed;
    }

    /// <summary>Remove worktree inteiro de um repo (volta a ser criado no próximo teste).</summary>
    public async Task RemoveWorktreeAsync(string repoId, string mirror, CancellationToken ct)
    {
        EnsureIdle();
        await worktrees.RemoveAsync(repoId, mirror, ct);
    }

    private void EnsureIdle()
    {
        if (runner.List().Count > 0) throw new InvalidOperationException("Há app rodando: use 'Parar tudo' antes de limpar.");
    }

    private static long SizeOf(string dir)
    {
        long n = 0;
        try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) n += f.Length; }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        return n;
    }
}
