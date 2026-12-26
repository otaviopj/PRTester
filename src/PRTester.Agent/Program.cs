using PRTester.Application;
using PRTester.Infrastructure;

// Raiz = pasta do executável (wwwroot ao lado dele), independente de onde foi iniciado.
// wwwroot: ao lado do exe (instalado) ou, rodando do código-fonte (bin\Debug), na pasta do projeto.
static string FindWebRoot()
{
    var beside = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (Directory.Exists(beside)) return beside;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
    {
        var cand = Path.Combine(d.FullName, "src", "PRTester.Agent", "wwwroot");
        if (Directory.Exists(cand)) return cand;
        cand = Path.Combine(d.FullName, "wwwroot");
        if (File.Exists(Path.Combine(cand, "index.html"))) return cand;
    }
    return beside;
}
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory, WebRootPath = FindWebRoot() });
builder.WebHost.UseUrls("http://127.0.0.1:5099");
builder.Services.AddSingleton<ConfigStore>();
builder.Services.AddSingleton<RepoService>();
builder.Services.AddSingleton<CloneService>();
builder.Services.AddSingleton<WorktreeService>();
builder.Services.AddSingleton<RunService>();
builder.Services.AddSingleton<MergeService>();
builder.Services.AddSingleton<StorageService>();
builder.Services.AddSingleton<ProfileStore>();
builder.Services.AddSingleton<TestJobService>();
builder.Services.AddSingleton<HistoryStore>();
builder.Services.AddSingleton<RequirementsService>();
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddSingleton<IGitService, GitService>();
var app = builder.Build();
var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));

if (args.Contains("--open"))
    app.Lifetime.ApplicationStarted.Register(() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://127.0.0.1:5099/") { UseShellExecute = true }));
// Sobra de crash: worktree temporário de merge nunca deve existir com o agente recém-iniciado. O principal (bin/obj) é mantido.
_ = Task.Run(async () =>
{
    try
    {
        var cfg = await app.Services.GetRequiredService<ConfigStore>().LoadAsync(default);
        var wt = app.Services.GetRequiredService<WorktreeService>();
        foreach (var r in cfg.Repos) await wt.RemoveAsync(r.Id + "-merge", r.MirrorPath, default);
    }
    catch (Exception e) { app.Logger.LogWarning("Limpeza de sobra falhou: {Msg}", e.Message); }
});
app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<RunService>().StopAll());
// R3: bloqueia DNS rebinding e CSRF de outros sites: Host e Origin precisam ser locais.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        string[] hosts = ["127.0.0.1:5099", "localhost:5099"];
        string[] origins = ["http://127.0.0.1:5099", "http://localhost:5099", "http://localhost:5173"];
        var origin = ctx.Request.Headers.Origin.ToString();
        if (!hosts.Contains(ctx.Request.Host.Value) || (origin.Length > 0 && !origins.Contains(origin))
            || ctx.Request.Headers["X-PRTester-Token"].ToString() != token)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = "Origem não permitida." });
            return;
        }
    }
    await next();
});
app.UseStaticFiles();

// Token efêmero (muda a cada início): embutido no index.html servido; o front envia em X-PRTester-Token.
async Task ServeIndex(HttpContext ctx)
{
    var indexFile = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"), "index.html");
    if (!File.Exists(indexFile))
    {
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ctx.Response.WriteAsync($"Interface não encontrada em {indexFile}. Rode 'npm run build' em web/ ou reinstale o PRTester.");
        return;
    }
    var html = await File.ReadAllTextAsync(indexFile);
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-store";
    await ctx.Response.WriteAsync(html.Replace("</head>", $"<meta name=\"prtester-token\" content=\"{token}\"></head>"));
}
app.MapGet("/", ServeIndex);

// Backup/restauração de config.json + profiles.json (senhas DPAPI só abrem no mesmo usuário/PC).
app.MapGet("/api/backup", (ConfigStore s) =>
{
    using var ms = new MemoryStream();
    using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        foreach (var n in new[] { "config.json", "profiles.json" })
        {
            var f = Path.Combine(s.DataRoot, n);
            if (File.Exists(f)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, f, n);
        }
    return Results.File(ms.ToArray(), "application/zip", $"prtester-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip");
});
app.MapPost("/api/restore", async (HttpRequest req, ConfigStore s, CancellationToken ct) =>
{
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms, ct); ms.Position = 0;
    try
    {
        using var zip = new System.IO.Compression.ZipArchive(ms);
        foreach (var n in new[] { "config.json", "profiles.json" })
            if (zip.GetEntry(n) is { } e)
            {
                await using var st = e.Open();
                await using var fs = File.Create(Path.Combine(s.DataRoot, n));
                await st.CopyToAsync(fs, ct);
            }
        return Results.Ok();
    }
    catch (InvalidDataException) { return Results.BadRequest(new { error = "Arquivo de backup inválido." }); }
});

app.MapGet("/api/config", async (ConfigStore s, CancellationToken ct) => await s.LoadAsync(ct));

// Procura clones existentes para a URL (caminho padrão + pastas-pai conhecidas).
app.MapPost("/api/repos/resolve", async (UrlRequest req, RepoService repos, ConfigStore s, CancellationToken ct) =>
{
    var cfg = await s.LoadAsync(ct);
    return Results.Ok(new
    {
        // Pasta já ocupada por outro repositório homônimo: sugere "dono-nome".
        defaultFolder = RepoUrl.CloneFolderFor(req.Url, cfg.DefaultCloneRoot),
        candidates = await repos.FindExistingClonesAsync(req.Url, ct),
    });
});

// Cadastra repositório a partir de um clone existente e cria o espelho (alternates).
app.MapPost("/api/repos", async (RegisterRequest req, RepoService repos, CancellationToken ct) =>
{
    try { return Results.Ok(await repos.RegisterAsync(req.Url, req.SourcePath, ct)); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});

// Primeiro checkout: inicia clone com progresso; consultar em /api/clone/{id}.
app.MapPost("/api/repos/clone", (CloneRequest req, CloneService clone) =>
{
    try { return Results.Ok(clone.Start(req.Url, req.Folder)); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});
app.MapGet("/api/clone/{id}", (string id, CloneService clone) =>
    clone.Get(id) is { } j ? Results.Ok(j) : Results.NotFound());

app.MapGet("/api/branches", async (string repoId, ConfigStore s, IGitService git, CancellationToken ct) =>
{
    var repo = (await s.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == repoId);
    if (repo is null) return Results.NotFound(new { error = "Repositório não cadastrado." });
    // Espelho desatualizado faz branch já remoto aparecer como "só local": atualiza ao listar (falha de rede não derruba).
    try { await RepoService.FetchAsync(repo.MirrorPath, ct); } catch (InvalidOperationException) { }
    var local = await git.ListLocalBranchesAsync(repo.SourcePath, ct);
    var mirror = await git.ListBranchesAsync(repo.MirrorPath, ct);
    var inUse = local.FirstOrDefault(b => b.IsCurrent)?.Name;
    var remoteNames = mirror.Select(b => b.Name).ToHashSet();
    var onlyLocal = local.Where(b => !remoteNames.Contains(b.Name)).Select(b => b with { LocalOnly = true });
    return Results.Ok(mirror.Concat(onlyLocal)
        .Select(b => b with { IsCurrent = b.Name == inUse })
        .OrderByDescending(b => b.LastCommit));
});

// Fetch no remoto e devolve a lista nova (sem alterar o clone do usuário). Falha de rede não derruba: devolve a lista antiga com aviso.
app.MapPost("/api/branches/refresh", async (RefreshRequest req, ConfigStore s, IGitService git, CancellationToken ct) =>
{
    var repo = (await s.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == req.RepoId);
    if (repo is null) return Results.NotFound(new { error = "Repositório não cadastrado." });
    string? warning = null;
    try { await RepoService.FetchAsync(repo.MirrorPath, ct); }
    catch (InvalidOperationException e) { warning = "Sem acesso ao remoto; lista pode estar desatualizada. " + e.Message.Split('\n')[0]; }
    var local = await git.ListLocalBranchesAsync(repo.SourcePath, ct);
    var mirror = await git.ListBranchesAsync(repo.MirrorPath, ct);
    var inUse = local.FirstOrDefault(b => b.IsCurrent)?.Name;
    var names = mirror.Select(b => b.Name).ToHashSet();
    var branches = mirror.Concat(local.Where(b => !names.Contains(b.Name)).Select(b => b with { LocalOnly = true }))
        .Select(b => b with { IsCurrent = b.Name == inUse }).OrderByDescending(b => b.LastCommit);
    return Results.Ok(new { branches, warning });
});

// Descobre os .csproj do branch direto no espelho (sem worktree).
app.MapGet("/api/projects/discover", async (string repoId, string branch, ConfigStore s, IGitService git, CancellationToken ct) =>
{
    var repo = (await s.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == repoId);
    if (repo is null) return Results.NotFound(new { error = "Repositório não cadastrado." });
    var found = (await git.ListBranchesAsync(repo.MirrorPath, ct)).FirstOrDefault(x => x.Name == branch);
    if (found is null) return Results.BadRequest(new { error = "Branch não encontrado no remoto (faça push para descobrir os projetos)." });
    try
    {
        var list = await ProjectInspector.DiscoverAsync(repo.MirrorPath, "refs/heads/" + found.Name, ct);
        return Results.Ok(list.Select(p => new { p.Name, p.Path, p.Kind, p.Framework }));
    }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});

// Inicia teste: worktree → restore → build. Branch precisa existir na lista (validação).
app.MapPost("/api/jobs", async (JobRequest req, ConfigStore s, IGitService git, TestJobService jobs, ProfileStore profiles, CancellationToken ct) =>
{
    var repo = (await s.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == req.RepoId);
    if (repo is null) return Results.NotFound(new { error = "Repositório não cadastrado." });
    var all = (await git.ListBranchesAsync(repo.MirrorPath, ct)).Concat(await git.ListLocalBranchesAsync(repo.SourcePath, ct));
    var b = all.FirstOrDefault(x => x.Name == req.Branch);
    if (b is null) return Results.BadRequest(new { error = "Branch não encontrado." });
    try
    {
        string? target = null;
        if (!string.IsNullOrEmpty(req.Target))
        {
            var t = all.FirstOrDefault(x => x.Name == req.Target);
            if (t is null) return Results.BadRequest(new { error = "Branch destino não encontrado." });
            target = t.Name;
        }
        DbProfile? profile = null;
        if (!string.IsNullOrEmpty(req.ProfileId))
        {
            profile = await profiles.GetAsync(req.ProfileId, ct);
            if (profile is null) return Results.BadRequest(new { error = "Perfil de banco não encontrado." });
            if (profile.Env == "Producao" && req.ConfirmProd != true)
                return Results.BadRequest(new { error = "Perfil de PRODUÇÃO exige confirmação explícita." });
        }
        var job = await jobs.StartAsync(repo.Id, b.Name, b.Sha, req.Projects, target, profile, ct);
        await s.UpdateAsync(c => c with { LastBranch = b.Name, LastRepoId = repo.Id }, ct);
        return Results.Ok(new { id = job.Id });
    }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});
app.MapGet("/api/jobs/{id}", (string id, TestJobService jobs) =>
{
    if (jobs.Get(id) is not { } j) return Results.NotFound();
    string[] tail; lock (j.Log) tail = [.. j.Log.TakeLast(200)];
    return Results.Ok(new { j.Id, j.Branch, Sha = j.Sha[..8], TargetSha = j.TargetSha?[..8], j.FetchWarning, j.State, j.Stage, j.Percent, j.ElapsedSeconds, j.Results, j.Apps, j.Check, j.MergeResults, j.Report, j.Steps, j.Problems, j.Tests, log = tail });
});

app.MapGet("/api/diagnostics", async (RequirementsService r, CancellationToken ct) => Results.Ok(await r.CheckAsync(ct)));
app.MapGet("/api/history", async (HistoryStore h, CancellationToken ct) => Results.Ok(await h.ListAsync(ct)));

// N1: simula merge sem build (rápido). Branches só locais não existem no espelho.
app.MapPost("/api/merge-check", async (MergeRequest req, ConfigStore s, MergeService merge, CancellationToken ct) =>
{
    var repo = (await s.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == req.RepoId);
    if (repo is null) return Results.NotFound(new { error = "Repositório não cadastrado." });
    if (req.Branch.StartsWith('-') || req.Target.StartsWith('-')) return Results.BadRequest(new { error = "Nome inválido." });
    try { return Results.Ok(await merge.CheckAsync(repo.MirrorPath, req.Branch, req.Target, ct)); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});
// Perfis de banco (senha nunca volta na API).
app.MapGet("/api/profiles", async (ProfileStore p, CancellationToken ct) => (await p.ListAsync(ct)).Select(ProfileStore.View));
app.MapPost("/api/profiles", async (DbProfileInput i, ProfileStore p, CancellationToken ct) =>
{
    try { return Results.Ok(await p.SaveAsync(i, ct)); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});
app.MapDelete("/api/profiles/{id}", async (string id, ProfileStore p, CancellationToken ct) => { await p.DeleteAsync(id, ct); return Results.Ok(); });
app.MapGet("/api/storage", (StorageService st) => Results.Ok(st.List()));
app.MapPost("/api/storage/clean", (StorageService st) =>
{
    try { return Results.Ok(new { freedBytes = st.CleanBuildOutputs() }); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
});
// Parar: encerra apps e apaga só o worktree temporário de merge (se sobrou). O principal fica: rodar de novo é rápido (bin/obj).
// Atualização: consulta o último release e, com 1 clique, roda o install.ps1 local e encerra o agente.
app.MapGet("/api/update", async (UpdateService u, IHostEnvironment env, bool? force, CancellationToken ct) =>
{
    if (env.IsDevelopment())
        return Results.Ok(new { current = "dev", available = false, dev = true });
    return Results.Ok(await u.CheckAsync(force == true, ct));
});
app.MapPost("/api/update/apply", async (UpdateService u, CancellationToken ct) =>
{
    var info = await u.CheckAsync(true, ct);
    if (!info.Available) return Results.BadRequest(new { error = "Já está na versão mais recente." });
    try { u.StartInstaller(); }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
    return Results.Ok(new { updating = info.Latest });
});
app.MapGet("/api/update/status", (UpdateService u) => Results.Ok(new { status = u.ReadStatus() }));

// Projetos (.csproj) que o tester executa: lista editável, nada fixo no código.
app.MapPost("/api/projects", async (ProjectsRequest req, ConfigStore s, CancellationToken ct) =>
{
    var names = req.Projects.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct().ToList();
    if (names.Any(p => !System.Text.RegularExpressions.Regex.IsMatch(p, @"^[A-Za-z0-9._][A-Za-z0-9._ -]*$")))
        return Results.BadRequest(new { error = "Nome de projeto inválido (use letras, números, ponto, hífen)." });
    if ((await s.LoadAsync(ct)).Repos.All(r => r.Id != req.RepoId)) return Results.NotFound(new { error = "Repositório não cadastrado." });
    await s.UpdateAsync(c => c with { Repos = [.. c.Repos.Select(r => r.Id == req.RepoId ? r with { Projects = names } : r)] }, ct);
    return Results.Ok(names);
});
app.MapPost("/api/stop", async (RunService run, TestJobService jobs, WorktreeService wt, ConfigStore s, CancellationToken ct) =>
{
    run.StopAll();
    if (!jobs.IsBusy)
        foreach (var r in (await s.LoadAsync(ct)).Repos)
        {
            wt.PurgeRuntimeConfig(r.Id);
            await wt.RemoveAsync(r.Id + "-merge", r.MirrorPath, ct);
        }
    return Results.Ok();
});

app.MapFallback(ServeIndex);
app.Run();

internal sealed record UrlRequest(string Url);
internal sealed record JobRequest(string RepoId, string Branch, string[] Projects, string? Target = null, string? ProfileId = null, bool? ConfirmProd = null);
internal sealed record ProjectsRequest(string RepoId, string[] Projects);
internal sealed record RefreshRequest(string RepoId);
internal sealed record MergeRequest(string RepoId, string Branch, string Target);
internal sealed record CloneRequest(string Url, string Folder);
internal sealed record RegisterRequest(string Url, string SourcePath);
