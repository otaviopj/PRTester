using PRTester.Domain;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public sealed class Release180Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Merge_de_teste_tem_os_dois_lados_e_commit_novo_impede_aprovar()
    {
        var repo = Path.Combine(_tmp, "repo");
        Directory.CreateDirectory(repo);
        await Git(repo, "init", "-q", "-b", "develop");
        await Commit(repo, "base.txt", "base");
        await Git(repo, "checkout", "-q", "-b", "feature");
        await Commit(repo, "feature.txt", "da pr");
        await Git(repo, "checkout", "-q", "develop");
        await Commit(repo, "develop.txt", "do destino");
        var target = (await Git(repo, "rev-parse", "develop")).Trim();
        var head = (await Git(repo, "rev-parse", "feature")).Trim();

        var merged = await new MergeService().CommitAsync(repo, target, head, default);
        var files = await Git(repo, "ls-tree", "--name-only", merged);
        Assert.Contains("feature.txt", files);
        Assert.Contains("develop.txt", files);
        Assert.Equal(target, (await Git(repo, "rev-parse", "develop")).Trim()); // nenhum branch mudou

        var review = new ReviewService(new WorktreeService(new ConfigStore(Path.Combine(_tmp, "data"))));
        var entry = new HistoryEntry("1", DateTimeOffset.Now, "demo", "feature", head[..8], "develop", [], "subiu", 1, "", head, target, true);
        // Sem origin o fetch falha: vira aviso, e sem conferir o remoto não aprova.
        var before = await review.CheckAsync(repo, entry, default);
        Assert.False(before.BranchMoved);
        Assert.NotNull(before.Warning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => review.EnsureCanApproveAsync(repo, entry, default));

        await Git(repo, "checkout", "-q", "feature");
        await Commit(repo, "extra.txt", "correção sem avisar");
        var after = await review.CheckAsync(repo, entry, default);
        Assert.True(after.BranchMoved);
        Assert.Equal("correção sem avisar", Assert.Single(after.Commits).Message);
        Assert.Equal(["extra.txt"], after.Files);
    }

    [Fact]
    public async Task Teste_com_merge_compila_e_executa_o_codigo_dos_dois_lados()
    {
        var repo = Path.Combine(_tmp, "origem");
        var app = Path.Combine(repo, "App");
        Directory.CreateDirectory(app);
        await Git(repo, "init", "-q", "-b", "develop");
        await Commit(repo, "App/App.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>""");
        await Commit(repo, "App/Program.cs", "System.Console.WriteLine(A.Text + \"+\" + B.Text);");
        await Commit(repo, "App/A.cs", "static class A { public const string Text = \"base\"; }");
        await Commit(repo, "App/B.cs", "static class B { public const string Text = \"base\"; }");
        await Git(repo, "checkout", "-q", "-b", "feature");
        await Commit(repo, "App/A.cs", "static class A { public const string Text = \"da-pr\"; }");
        await Git(repo, "checkout", "-q", "develop");
        await Commit(repo, "App/B.cs", "static class B { public const string Text = \"do-destino\"; }");

        var store = new ConfigStore(Path.Combine(_tmp, "data"));
        var mirror = Path.Combine(_tmp, "data", "repos", "demo.git");
        await RepoService.EnsureMirrorAsync(repo, repo, mirror, default);
        await store.UpdateAsync(c => c with { Repos = [new RepoConfig("demo", "demo", repo, repo, mirror)] }, default);
        var history = new HistoryStore(store);
        var jobs = new TestJobService(store, new WorktreeService(store), new RunService(), new MergeService(), history);
        var head = (await Git(repo, "rev-parse", "feature")).Trim();

        var job = await jobs.StartAsync("demo", "feature", head, ["App"], "develop", null, default, runMerged: true);
        for (var i = 0; i < 1800 && job.State is "queued" or "running"; i++) await Task.Delay(100);

        Assert.True(job.State == "done", job.Stage + "\n" + string.Join('\n', job.Log));
        Assert.True(job.Merged);
        Assert.True(job.Log.Any(l => l.Contains("da-pr+do-destino")), string.Join('\n', job.Log));
        var entry = Assert.Single(await history.ListAsync(default));
        Assert.Equal((head, true, "compilou"), (entry.FullSha, entry.Merged, entry.Outcome));
    }

    [Fact]
    public async Task Aprovacao_fica_no_historico_e_pode_ser_desfeita()
    {
        var history = new HistoryStore(new ConfigStore(_tmp));
        await history.AddAsync(new HistoryEntry("1", DateTimeOffset.Now, "demo", "b", "abc", null, [], "subiu", 1, "r"), default);
        await history.SetApprovalAsync("1", DateTimeOffset.Now, default);
        Assert.NotNull((await history.ListAsync(default))[0].ApprovedAt);
        await history.SetApprovalAsync("1", null, default);
        Assert.Null((await history.ListAsync(default))[0].ApprovedAt);
        Assert.Null(await history.SetApprovalAsync("nao-existe", null, default));
    }

    public void Dispose()
    {
        if (!Directory.Exists(_tmp)) return;
        foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_tmp, true);
    }

    private static Task<string> Git(string repo, params string[] args) => GitCli.RunAsync(repo, default, args);

    private static async Task Commit(string repo, string file, string message)
    {
        await File.WriteAllTextAsync(Path.Combine(repo, file), message);
        await Git(repo, "add", file);
        await Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }
}
