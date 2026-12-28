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
    /// <summary>Pedido: rodar o resultado do merge. Merged = o que foi compilado já é o merge.</summary>
    public bool RunMerged { get; init; }
    public bool Merged { get; set; }
    public DbProfile? Profile { get; init; }
    public MergeCheck? Check { get; set; }
    public Dictionary<string, string> MergeResults { get; } = new();
    public string? Report { get; set; }
    public List<string> Errors { get; } = [];
    public List<TestStep> Steps { get; } = [];
    public CancellationTokenSource Cancellation { get; } = new();
    public bool AllowServices { get; init; }
    public string? Baseline { get; set; } // erro de build comparado com o destino
    public Dictionary<string, TestSummary> Tests { get; } = new(); // projeto de teste -> resultado
    public IReadOnlyList<BuildError> Problems { get; set; } = [];

    /// <summary>Conclui a etapa em andamento e inicia a próxima.</summary>
    public void Begin(string key)
    {
        Close("done");
        var i = Steps.FindIndex(s => s.Key == key);
        if (i >= 0) Steps[i] = Steps[i] with { Status = "current" };
    }

    /// <summary>Encerra a etapa em andamento com o status dado.</summary>
    public void Close(string status)
    {
        for (var i = 0; i < Steps.Count; i++)
            if (Steps[i].Status == "current") Steps[i] = Steps[i] with { Status = status };
    }
}

public sealed record TestStep(string Key, string Title, string Status = "todo"); // todo|current|done|error

/// <summary>Fila de compilação: 1 por vez; apps de repositórios diferentes seguem rodando. Etapas: worktree → restore → build.</summary>
public sealed partial class TestJobService(ConfigStore store, WorktreeService worktrees, RunService runner, MergeService merges, HistoryStore history)
{
    private readonly ConcurrentDictionary<string, TestJob> _jobs = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsBusy => _gate.CurrentCount == 0;

    public TestJob? Get(string id) => _jobs.GetValueOrDefault(id);

    public bool Cancel(string id)
    {
        if (Get(id) is not { State: "queued" or "running" } job) return false;
        job.Cancellation.Cancel();
        return true;
    }

    public async Task<TestJob> StartAsync(string repoId, string branch, string sha, string[] projects, string? target, DbProfile? profile, CancellationToken ct, bool allowServices = false, bool runMerged = false)
    {
        var cfg = await store.LoadAsync(ct);
        var repo = cfg.Repos.FirstOrDefault(r => r.Id == repoId) ?? throw new InvalidOperationException("Repositório não cadastrado.");
        if (projects.Length == 0) throw new InvalidOperationException("Escolha pelo menos 1 projeto.");
        if (projects.Any(p => !ProjectName().IsMatch(p))) throw new InvalidOperationException("Nome de projeto inválido.");
        var fullSha = await worktrees.ResolveShaAsync(repo.MirrorPath, sha, ct);

        var job = new TestJob { Id = Guid.NewGuid().ToString("N"), RepoId = repoId, Branch = branch, Sha = fullSha, Projects = projects, Target = target, Profile = profile, AllowServices = allowServices, RunMerged = runMerged && target is not null };
        job.Steps.AddRange([new("fetch", "Atualizar"), new("worktree", "Preparar"), new("build", "Compilar"), new("start", "Iniciar")]);
        if (job.RunMerged) job.Steps.Insert(1, new("merge", "Merge"));
        else if (target is not null) job.Steps.Add(new("merge", "Merge"));
        _jobs[job.Id] = job;
        _ = Task.Run(() => RunAsync(job, repo.MirrorPath));
        return job;
    }

    private async Task RunAsync(TestJob job, string mirror)
    {
        var ct = job.Cancellation.Token;
        try { await _gate.WaitAsync(ct); }
        catch (OperationCanceledException) { job.Stage = "Cancelado"; job.State = "error"; return; }
        var sw = Stopwatch.StartNew();
        void Line(string l)
        {
            lock (job.Log)
            {
                job.Log.Add(l); if (job.Log.Count > 2000) job.Log.RemoveRange(0, 500);
                if (job.Errors.Count < 30 && TestReport.IsError(l) && !job.Errors.Contains(l.Trim())) job.Errors.Add(l.Trim());
            }
            job.ElapsedSeconds = sw.Elapsed.TotalSeconds;
        }
        try
        {
            job.State = "running";
            // Encerra o teste anterior antes de mexer no worktree: app rodando trava DLL/EXE e o build falha.
            // Só o mesmo repositório é encerrado: apps de outros continuam rodando.
            await runner.StopAsync(job.RepoId, ct);
            worktrees.PurgeRuntimeConfig(job.RepoId);
            job.Begin("fetch");
            await RefreshAsync(job, mirror, Line);
            ct.ThrowIfCancellationRequested();
            var buildSha = job.Sha;
            if (job.RunMerged)
            {
                job.Begin("merge");
                buildSha = await MergeCommitAsync(job, mirror, Line, ct);
            }
            job.Begin("worktree");
            job.Stage = "Preparando worktree"; Line($"> worktree em {buildSha[..8]} ({(job.Merged ? $"{job.Branch} + {job.Target}" : job.Branch)})");
            var wt = await worktrees.EnsureAsync(job.RepoId, mirror, buildSha, ct);

            var builder = new ProjectBuilder(wt, Line, ct);
            var projects = job.Projects.Select(name => ProjectInspector.Read(WorktreeService.FindProject(wt, name)
                ?? throw new InvalidOperationException($"Projeto {name}.csproj não encontrado neste branch."))).ToList();
            if (!job.AllowServices && projects.Any(p => p.Kind == "service"))
                throw new InvalidOperationException("Há Windows Service na seleção: marque a confirmação de instalação do serviço.");
            var tests = projects.Where(p => p.Kind == "test").ToList();
            var apps = projects.Where(p => p.Kind is not ("test" or "library" or "mobile")).ToList();
            if (tests.Count > 0) job.Steps.Insert(job.Steps.FindIndex(s => s.Key == "start"), new("test", "Testar"));
            if (apps.Count == 0) job.Steps.RemoveAll(s => s.Key == "start");

            job.Begin("build");
            var total = projects.Count * 2; var step = 0;
            foreach (var p in projects)
            {
                job.Stage = $"Restaurando pacotes ({p.Name})"; job.Percent = step * 100 / total; Line($"> restore {p.Name}");
                if (!await builder.RestoreAsync(p)) { job.Results[p.Name] = "error"; throw new InvalidOperationException($"Restore falhou em {p.Name}."); }
                step++;
                job.Stage = $"Compilando ({p.Name})"; job.Percent = step * 100 / total; Line($"> build {p.Name}");
                if (!await builder.BuildAsync(p)) { job.Results[p.Name] = "error"; throw new InvalidOperationException($"Build falhou em {p.Name}."); }
                job.Results[p.Name] = "built"; step++;
            }
            if (tests.Count > 0)
            {
                job.Begin("test");
                foreach (var p in tests)
                {
                    job.Stage = $"Testando ({p.Name})"; Line($"> test {p.Name}");
                    var summary = await builder.TestAsync(p);
                    job.Tests[p.Name] = summary;
                    job.Results[p.Name] = summary.Ok ? "tested" : "tests-failed";
                }
                if (tests.Any(p => !job.Tests[p.Name].Ok)) job.Close("error");
            }
            if (apps.Count > 0) job.Begin("start");
            foreach (var p in apps)
            {
                job.Stage = $"Iniciando {p.Name}"; Line($"> start {p.Name}");
                var app = await runner.StartAsync(job.RepoId, wt, p, () => builder.TargetPathAsync(p), Line, ct, job.Profile);
                if (app.Kind != "finished") job.Apps.Add(app);
                job.Results[p.Name] = app.Warning is not null ? "running-with-error" : app.Kind == "finished" ? "executed" : "running";
                if (app.Kind == "finished" && app.Warning is not null) job.Apps.Add(app);
                Line(app.Url is not null ? $"> {p.Name} em {app.Url}" : app.Kind == "finished" ? $"> {p.Name} terminou" : app.Service is not null ? $"> {p.Name} instalado como {app.Service}" : $"> {p.Name} aberto (pid {app.Pid})");
            }
            if (job.Target is not null && !job.Merged)
            {
                job.Begin("merge");
                await MergePhaseAsync(job, mirror, Line, ct);
                if (job.Check is { Clean: false } || job.MergeResults.Values.Any(v => v is "error" or "tests-failed")) job.Close("error");
            }
            job.Close("done");
            job.Percent = 100;
            job.Stage = job.Apps.Any(a => a.Warning is not null) ? "Há app com erro"
                : job.Tests.Values.Any(t => !t.Ok) ? "Há testes falhando"
                : job.Check is { Clean: false } ? "Merge com conflito"
                : job.Apps.Count > 0 ? "Rodando" : "Concluído";
            await FinishAsync(job, "done");
        }
        catch (Exception e)
        {
            var message = ct.IsCancellationRequested ? "Cancelado pelo usuário" : e.Message;
            Line("ERRO: " + message);
            if (!ct.IsCancellationRequested && job.Target is not null && job.Results.ContainsValue("error"))
                await CompareWithTargetAsync(job, mirror, Line, ct);
            job.Stage = ct.IsCancellationRequested ? "Cancelado pelo usuário" : e.Message;
            if (job.State == "running") {
                try { await runner.StopAsync(job.RepoId, default); }
                catch (InvalidOperationException x) { Line("! " + x.Message); }
                job.Apps.Clear();
            } // não deixa app órfão de um teste que falhou
            job.Close("error");
            await FinishAsync(job, "error");
        }
        finally { job.ElapsedSeconds = sw.Elapsed.TotalSeconds; _gate.Release(); }
    }

    /// <summary>O relatório precisa existir antes do estado final: a tela para de consultar quando o estado muda.</summary>
    private async Task FinishAsync(TestJob job, string state)
    {
        var failure = state == "error" ? job.Stage : null;
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        lock (job.Log)
        {
            job.Report = TestReport.Build(job, failure, store.DataRoot);
            job.Problems = BuildErrors.Parse(job.Errors, s => TestReport.Sanitize(s, job.RepoId, store.DataRoot, user));
        }
        try
        {
            await history.AddAsync(new HistoryEntry(job.Id, DateTimeOffset.Now, job.RepoId, job.Branch, job.Sha[..8], job.Target,
                job.Projects, TestReport.Outcome(job, failure), job.ElapsedSeconds, job.Report,
                job.Sha, job.TargetSha, job.Merged), default);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (job.Log) job.Log.Add("! histórico não gravado: " + e.Message); }
        job.State = state;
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

    /// <summary>Gera no espelho o commit "destino + branch" para compilar e rodar. Com conflito não há o que rodar.</summary>
    private async Task<string> MergeCommitAsync(TestJob job, string mirror, Action<string> line, CancellationToken ct)
    {
        job.Stage = $"Aplicando merge com {job.Target}"; line($"> merge {job.Branch} + {job.Target}");
        job.Check = await merges.CheckAsync(mirror, job.Branch, job.Target!, ct);
        line("> " + job.Check.Details);
        if (!job.Check.Clean)
            throw new InvalidOperationException($"Merge com conflito em {job.Check.Conflicts.Count} arquivo(s): não há o que rodar. Atualize o branch com {job.Target} e resolva.");
        var commit = await merges.CommitAsync(mirror, job.TargetSha ?? throw new InvalidOperationException("Destino não encontrado no remoto."), job.Sha, ct);
        job.Merged = true;
        return commit;
    }

    /// <summary>N1 (merge-tree) + N2 (merge real em worktree efêmero) + N3 (build do resultado). Efêmero é apagado ao fim.</summary>
    private async Task MergePhaseAsync(TestJob job, string mirror, Action<string> line, CancellationToken ct)
    {
        job.Stage = $"Simulando merge com {job.Target}"; line($"> N1 merge-tree {job.Branch} + {job.Target}");
        job.Check = await merges.CheckAsync(mirror, job.Branch, job.Target!, default);
        line("> " + job.Check.Details);
        if (!job.Check.Clean) return;

        var mid = job.RepoId + "-merge";
        try
        {
            var targetSha = job.TargetSha ?? await worktrees.ResolveShaAsync(mirror, job.Target!, default);
            job.Stage = "Aplicando merge (worktree temporário)"; line("> N2 merge --no-commit --no-ff");
            var wt = await worktrees.EnsureAsync(mid, mirror, job.Sha, ct);
            await GitCli.RunAsync(wt, default, "-c", "user.name=PRTester", "-c", "user.email=prtester@local", "merge", "--no-commit", "--no-ff", targetSha);

            var builder = new ProjectBuilder(wt, line, ct);
            foreach (var name in job.Projects)
            {
                var path = WorktreeService.FindProject(wt, name);
                if (path is null) { job.MergeResults[name] = "projeto ausente"; continue; }
                var p = ProjectInspector.Read(path);
                job.Stage = $"Build pós-merge ({name})"; line($"> N3 build pós-merge {name}");
                var ok = await builder.RestoreAsync(p) && await builder.BuildAsync(p);
                if (ok && p.Kind == "test")
                {
                    job.Stage = $"Testes pós-merge ({name})";
                    job.MergeResults[name] = (await builder.TestAsync(p)).Ok ? "built" : "tests-failed";
                }
                else job.MergeResults[name] = ok ? "built" : "error";
            }
        }
        catch (InvalidOperationException e) { line("! merge: " + e.Message); job.MergeResults["merge"] = "error"; }
        finally { await worktrees.RemoveAsync(mid, mirror, default); }
    }

    /// <summary>Compila os mesmos projetos no destino para dizer se o erro é novo do branch. Não entra nos erros do teste.</summary>
    private async Task CompareWithTargetAsync(TestJob job, string mirror, Action<string> line, CancellationToken ct)
    {
        var mid = job.RepoId + "-merge";
        var broken = job.Results.First(r => r.Value == "error").Key;
        var codes = new HashSet<string>();
        try
        {
            job.Stage = $"Comparando com {job.Target}"; line($"> comparando o erro com {job.Target}");
            var wt = await worktrees.EnsureAsync(mid, mirror, job.TargetSha ?? await worktrees.ResolveShaAsync(mirror, job.Target!, ct), ct);
            var path = WorktreeService.FindProject(wt, broken);
            if (path is null) { job.Baseline = $"O projeto {broken} não existe em {job.Target}."; return; }
            // Saída vai só para o log: erro do destino não pode aparecer como erro do branch.
            var builder = new ProjectBuilder(wt, l => { lock (job.Log) job.Log.Add("[destino] " + l); if (BuildErrors.Code(l) is { } c) codes.Add(c); }, ct);
            var p = ProjectInspector.Read(path);
            var ok = await builder.RestoreAsync(p) && await builder.BuildAsync(p);
            var mine = BuildErrors.Parse(job.Errors, s => s).Select(e => e.Code).OfType<string>().ToHashSet();
            job.Baseline = ok ? $"{broken} compila em {job.Target}: o erro foi introduzido pelo branch."
                : mine.Overlaps(codes) ? $"{broken} também falha em {job.Target} com {string.Join(", ", mine.Intersect(codes))}: o erro já existia."
                : $"{broken} também falha em {job.Target}, mas com outro erro.";
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or IOException) { line("! comparação: " + e.Message); }
        finally { await worktrees.RemoveAsync(mid, mirror, default); }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._][A-Za-z0-9._ -]*$")]
    private static partial Regex ProjectName();
}
