using PRTester.Domain;

namespace PRTester.Infrastructure;

public sealed record CloneCandidate(string Path, string Origin);

public sealed class RepoService(ConfigStore store)
{
    /// <summary>Procura clones com o mesmo origin: caminho padrão e pastas-pai de repositórios já cadastrados.</summary>
    public async Task<IReadOnlyList<CloneCandidate>> FindExistingClonesAsync(string url, CancellationToken ct)
    {
        var cfg = await store.LoadAsync(ct);
        var wanted = RepoUrl.Normalize(url);
        var roots = new List<string> { cfg.DefaultCloneRoot };
        roots.AddRange(cfg.Repos.Select(r => Path.GetDirectoryName(r.SourcePath)).OfType<string>());

        var found = new List<CloneCandidate>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(Path.Combine(dir, ".git")) && !File.Exists(Path.Combine(dir, ".git"))) continue;
                var origin = await TryGetOriginAsync(dir, ct);
                if (origin is not null && RepoUrl.Normalize(origin) == wanted) found.Add(new(dir, origin));
            }
        return found;
    }

    public async Task<RepoConfig> RegisterAsync(string url, string sourcePath, CancellationToken ct)
    {
        if (!Directory.Exists(sourcePath)) throw new InvalidOperationException("Pasta do clone não existe.");
        var origin = await TryGetOriginAsync(sourcePath, ct)
            ?? throw new InvalidOperationException("A pasta não é um clone git com origin.");
        if (RepoUrl.Normalize(origin) != RepoUrl.Normalize(url))
            throw new InvalidOperationException($"O origin da pasta ({origin}) não corresponde à URL informada.");

        var name = RepoUrl.NameFrom(url);
        var id = RepoUrl.IdFor(url, (await store.LoadAsync(ct)).Repos);
        var mirror = Path.Combine(store.DataRoot, "repos", id + ".git");
        await EnsureMirrorAsync(origin, sourcePath, mirror, ct);

        var repo = new RepoConfig(id, name, origin, sourcePath, mirror);
        await store.UpdateAsync(c =>
        {
            // Config antiga tinha uma lista global: fixa em cada repo já cadastrado antes de entrar um novo.
            var global = c.Projects ?? [];
            var others = c.Repos.Where(r => r.Id != id).Select(r => r with { Projects = r.Projects ?? [.. global] });
            var previous = c.Repos.FirstOrDefault(r => r.Id == id);
            // Recadastro mantém a lista do repo; o primeiro repo herda a global; os demais começam vazios.
            List<string> projects = previous is not null ? previous.Projects ?? [.. global] : c.Repos.Count == 0 ? [.. global] : [];
            repo = repo with { Projects = projects, Hidden = previous?.Hidden };
            return c with { Repos = [.. others, repo], LastRepoId = id };
        }, ct);
        return repo;
    }

    /// <summary>Espelho bare que usa os objetos do clone do usuário (alternates); fetch só baixa o que falta.</summary>
    public static async Task EnsureMirrorAsync(string origin, string sourcePath, string mirrorPath, CancellationToken ct)
    {
        if (!File.Exists(Path.Combine(mirrorPath, "HEAD")))
        {
            Directory.CreateDirectory(mirrorPath);
            await GitCli.RunAsync(mirrorPath, ct, "init", "--bare", "--quiet");
            await GitCli.RunAsync(mirrorPath, ct, "remote", "add", "origin", origin);
        }
        var alt = Path.Combine(mirrorPath, "objects", "info", "alternates");
        var srcObjects = ResolveObjectsDir(sourcePath);
        Directory.CreateDirectory(Path.GetDirectoryName(alt)!);
        await File.WriteAllTextAsync(alt, srcObjects.Replace('\\', '/') + "\n", ct);
        await FetchAsync(mirrorPath, ct);
    }

    public static Task FetchAsync(string mirrorPath, CancellationToken ct) =>
        GitCli.RunAsync(mirrorPath, ct, "fetch", "--prune", "--no-tags", "origin", "+refs/heads/*:refs/heads/*");

    private static string ResolveObjectsDir(string sourcePath)
    {
        var dotGit = Path.Combine(sourcePath, ".git");
        if (File.Exists(dotGit)) // clone é um worktree: seguir gitdir
        {
            var gitdir = File.ReadAllText(dotGit).Replace("gitdir:", "").Trim();
            var common = Path.Combine(gitdir, "commondir");
            var main = File.Exists(common) ? Path.GetFullPath(Path.Combine(gitdir, File.ReadAllText(common).Trim())) : gitdir;
            return Path.Combine(main, "objects");
        }
        return Path.Combine(dotGit, "objects");
    }

    private static async Task<string?> TryGetOriginAsync(string dir, CancellationToken ct)
    {
        try { return (await GitCli.RunAsync(dir, ct, "config", "--get", "remote.origin.url")).Trim(); }
        catch (InvalidOperationException) { return null; }
    }
}
