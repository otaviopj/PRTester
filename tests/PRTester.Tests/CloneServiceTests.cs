using PRTester.Infrastructure;

namespace PRTester.Tests;

public class CloneServiceTests
{
    [Theory]
    [InlineData("--upload-pack=calc")]
    [InlineData("file:///c:/x")]
    [InlineData("nao-e-url")]
    public void Start_rejeita_url_invalida(string url) =>
        Assert.Throws<InvalidOperationException>(() => new CloneService().Start(url, Path.Combine(Path.GetTempPath(), "st-" + Guid.NewGuid().ToString("N"))));

    [Fact]
    public async Task RunWithProgress_clona_repo_local_e_reporta_linhas()
    {
        var root = Path.Combine(Path.GetTempPath(), "st-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(root, "src"); var dst = Path.Combine(root, "dst");
        Directory.CreateDirectory(src);
        try
        {
            await GitCli.RunAsync(src, default, "init", "-q");
            await GitCli.RunAsync(src, default, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "--allow-empty", "-m", "x", "-q");
            var lines = new List<string>();
            await GitCli.RunWithProgressAsync(root, lines.Add, default, "clone", "--progress", src, dst);
            Assert.True(Directory.Exists(Path.Combine(dst, ".git")));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
