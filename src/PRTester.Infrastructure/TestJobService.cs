using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

public sealed class TestJob
{
    public required string Id { get; init; }
    public required string RepoId { get; init; }
    public required string Branch { get; init; }
    public required string Sha { get; set; }
    public string? TargetSha { get; set; }
    public string? FetchWarning { get; set; }
    public required string[] Projects { get; init; }
    public string State { get; set; } = "queued"; // queued|running|done|error
    public string Stage { get; set; } = "Na fila";
    public int? Percent { get; set; }
    public double ElapsedSeconds { get; set; }
    public List<string> Log { get; } = [];
    public Dictionary<string, string> Results { get; } = new(); // projeto -> built|running|error
    public List<RunningApp> Apps { get; } = [];
    public string? Target { get; init; }
    public DbProfile? Profile { get; init; }
    public MergeCheck? Check { get; set; }
    public Dictionary<string, string> MergeResults { get; } = new();
    public string? Report { get; set; }
}

/// <summary>Fila de testes: 1 por vez (worktree único). Etapas: worktree → restore → build.</summary>
public sealed partial class TestJobService(ConfigStore store, WorktreeService worktrees, RunService runner, MergeService merges)
{
    private readonly ConcurrentDictionary<string, TestJob> _jobs = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsBusy => _gate.CurrentCount == 0;

    public TestJob? Get(string id) => _jobs.GetValueOrDefault(id);

    public async Task<TestJob> StartAsync(string repoId, string branch, string sha, string[] projects, string? target, DbProfile? profile, CancellationToken ct)
    {
        var cfg = await store.LoadAsync(ct);
        var repo = cfg.Repos.FirstOrDefault(r => r.Id == repoId) ?? throw new InvalidOperationException("Repositório não cadastrado.");
        if (projects.Length == 0) throw new InvalidOperationException("Escolha pelo menos 1 projeto.");
        if (projects.Any(p => !ProjectName().IsMatch(p))) throw new InvalidOperationException("Nome de projeto inválido.");
        var fullSha = await worktrees.ResolveShaAsync(repo.MirrorPath, sha, ct);

        var job = new TestJob { Id = Guid.NewGuid().ToString("N"), RepoId = repoId, Branch = branch, Sha = fullSha, Projects = projects, Target = target, Profile = profile };
        _jobs[job.Id] = job;
        _ = Task.Run(() => RunAsync(job, repo.MirrorPath));
        return job;
    }

    private async Task RunAsync(TestJob job, string mirror)
    {
        await _gate.WaitAsync();
        var sw = Stopwatch.StartNew();
        void Line(string l) { lock (job.Log) { job.Log.Add(l); if (job.Log.Count > 2000) job.Log.RemoveRange(0, 500); } job.ElapsedSeconds = sw.Elapsed.TotalSeconds; }
        try
        {
            job.State = "running";
            await RefreshAsync(job, mirror, Line);
            job.Stage = "Preparando worktree"; Line($"> worktree em {job.Sha[..8]} ({job.Branch})");
            var wt = await worktrees.EnsureAsync(job.RepoId, mirror, job.Sha, default);

            var msbuild = await MsBuildLocator.FindAsync(default)
                ?? throw new InvalidOperationException("MSBuild do Visual Studio não encontrado (vswhere). Instale o VS Build Tools.");
            Line($"> msbuild: {msbuild}");

            var total = job.Projects.Length * 2; var step = 0;
            foreach (var name in job.Projects)
            {
                var proj = WorktreeService.FindProject(wt, name) ?? throw new InvalidOperationException($"Projeto {name}.csproj não encontrado neste branch.");
                var sln = wt + "\\";

                job.Stage = $"Restaurando pacotes ({name})"; job.Percent = step * 100 / total; Line($"> restore {name}");
                if (await ProcRunner.RunLinesAsync(msbuild, [proj, "/t:Restore", "/p:RestoreRecursive=true", "/p:RestorePackagesConfig=true", $"/p:SolutionDir={sln}", "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)], wt, Line, default) != 0)
                { job.Results[name] = "error"; throw new InvalidOperationException($"Restore falhou em {name}."); }
                step++;

                job.Stage = $"Compilando ({name})"; job.Percent = step * 100 / total; Line($"> build {name}");
                if (await ProcRunner.RunLinesAsync(msbuild, [proj, "/t:Build", "/p:Configuration=Debug", $"/p:SolutionDir={sln}", "/m", "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)], wt, Line, default) != 0)
                { job.Results[name] = "error"; throw new InvalidOperationException($"Build falhou em {name}."); }
                job.Results[name] = "built"; step++;
            }
            runner.StopAll(); // 1 teste por vez: encerra o que estava rodando antes
            foreach (var name in job.Projects)
            {
                job.Stage = $"Iniciando {name}"; Line($"> start {name}");
                var proj = WorktreeService.FindProject(wt, name)!;
                var app = await runner.StartAsync(wt, name, proj, Line, default, job.Profile);
                job.Apps.Add(app); job.Results[name] = "running";
                Line(app.Url is null ? $"> {name} aberto (pid {app.Pid})" : $"> {name} em {app.Url}");
            }
            if (job.Target is not null) await MergePhaseAsync(job, mirror, msbuild, Line);
            job.Percent = 100; job.Stage = job.Check is { Clean: false } ? "Rodando (merge com conflito)" : "Rodando"; job.State = "done";
        }
        catch (Exception e)
        {
            Line("ERRO: " + e.Message); job.Stage = e.Message; job.State = "error";
        }
        finally { job.ElapsedSeconds = sw.Elapsed.TotalSeconds; _gate.Release(); }
    }

    /// <summary>Fetch no início de cada execução: usa o commit mais novo do branch e do destino e registra os dois SHAs.</summary>
    private async Task RefreshAsync(TestJob job, string mirror, Action<string> line)
    {
        job.Stage = "Atualizando do remoto (fetch)"; line("> fetch origin");
        try { await RepoService.FetchAsync(mirror, default); }
        catch (InvalidOperationException e)
        {
            job.FetchWarning = "Fetch falhou; commits podem estar desatualizados. " + e.Message.Split('\n')[0];
            line("! " + job.FetchWarning);
        }
        try
        {
            var latest = await worktrees.ResolveShaAsync(mirror, "refs/heads/" + job.Branch, default);
            if (latest.Length > 0 && latest != job.Sha)
            {
                line($"> branch avançou: {job.Sha[..8]} → {latest[..8]}");
                job.Sha = latest;
            }
        }
        catch (InvalidOperationException) { /* branch só local: mantém o SHA da lista */ }
        if (job.Target is not null)
        {
            try { job.TargetSha = await worktrees.ResolveShaAsync(mirror, "refs/heads/" + job.Target, default); }
            catch (InvalidOperationException) { }
        }
        line($"> commit testado {job.Sha[..8]}" + (job.TargetSha is { } t ? $" · destino {job.Target} {t[..8]}" : ""));
    }

    /// <summary>N1 (merge-tree) + N2 (merge real em worktree efêmero) + N3 (build do resultado). Efêmero é apagado ao fim.</summary>
    private async Task MergePhaseAsync(TestJob job, string mirror, string msbuild, Action<string> line)
    {
        job.Stage = $"Simulando merge com {job.Target}"; line($"> N1 merge-tree {job.Branch} + {job.Target}");
        job.Check = await merges.CheckAsync(mirror, job.Branch, job.Target!, default);
        line("> " + job.Check.Details);
        if (!job.Check.Clean) { job.Report = MergeService.Report(job.Check, job.Results, null, job.Sha, job.TargetSha, job.FetchWarning); return; }

        var mid = job.RepoId + "-merge";
        try
        {
            var targetSha = job.TargetSha ?? await worktrees.ResolveShaAsync(mirror, job.Target!, default);
            job.Stage = "Aplicando merge (worktree temporário)"; line("> N2 merge --no-commit --no-ff");
            var wt = await worktrees.EnsureAsync(mid, mirror, job.Sha, default);
            await GitCli.RunAsync(wt, default, "-c", "user.name=PRTester", "-c", "user.email=prtester@local", "merge", "--no-commit", "--no-ff", targetSha);

            foreach (var name in job.Projects)
            {
                var proj = WorktreeService.FindProject(wt, name);
                if (proj is null) { job.MergeResults[name] = "projeto ausente"; continue; }
                var sln = wt + "\\";
                job.Stage = $"Build pós-merge ({name})"; line($"> N3 build pós-merge {name}");
                var ok = await ProcRunner.RunLinesAsync(msbuild, [proj, "/t:Restore", "/p:RestoreRecursive=true", "/p:RestorePackagesConfig=true", $"/p:SolutionDir={sln}", "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)], wt, line, default) == 0
                      && await ProcRunner.RunLinesAsync(msbuild, [proj, "/t:Build", "/p:Configuration=Debug", $"/p:SolutionDir={sln}", "/m", "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)], wt, line, default) == 0;
                job.MergeResults[name] = ok ? "built" : "error";
            }
        }
        catch (InvalidOperationException e) { line("! merge: " + e.Message); job.MergeResults["merge"] = "error"; }
        finally { await worktrees.RemoveAsync(mid, mirror, default); }
        job.Report = MergeService.Report(job.Check, job.Results, job.MergeResults, job.Sha, job.TargetSha, job.FetchWarning);
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex ProjectName();
}
