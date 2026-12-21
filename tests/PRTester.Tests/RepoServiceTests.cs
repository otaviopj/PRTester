using System.Diagnostics;
using PRTester.Infrastructure;

namespace PRTester.Tests;

public class RepoServiceTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "prtester-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("https://github.com/Acme/Demo.App.git", "https://github.com/acme/demo.app")]
    [InlineData("https://user:tok@github.com/Acme/Demo.App/", "https://github.com/acme/demo.app")]
    [InlineData("git@github.com:Acme/Demo.App.git", "https://github.com/acme/demo.app")]
    public void Normalize_equivale_formas_da_mesma_url(string input, string expected) =>
        Assert.Equal(expected, RepoUrl.Normalize(input));

    [Fact]
    public async Task Espelho_enxerga_branches_do_clone_sem_copiar_objetos()
    {
        var upstream = Path.Combine(_tmp, "upstream"); var clone = Path.Combine(_tmp, "clone"); var mirror = Path.Combine(_tmp, "mirror.git");
        Directory.CreateDirectory(upstream);
        await G(upstream, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(upstream, "a.txt"), "a");
        await G(upstream, "add", "."); await G(upstream, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-qm", "c1");
        await G(upstream, "branch", "feature/x");
        await G(_tmp, "clone", "-q", upstream, clone);

        await RepoService.EnsureMirrorAsync(upstream, clone, mirror, default);

        var branches = await new GitService().ListBranchesAsync(mirror, default);
        Assert.Contains(branches, b => b.Name == "feature/x");
        Assert.True(File.Exists(Path.Combine(mirror, "objects", "info", "alternates")));
    }

    private static async Task G(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!; await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
    }

    public void Dispose() { try { foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(_tmp, true); } catch { } }
}
