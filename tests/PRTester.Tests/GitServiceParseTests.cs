using PRTester.Infrastructure;

namespace PRTester.Tests;

public class GitServiceParseTests
{
    [Fact]
    public void Parse_ordena_do_mais_recente_e_marca_atual()
    {
        var raw = "origin/old|a1|2026-01-01T10:00:00+00:00|Ana\norigin/hotfix/X|b2|2026-12-01T10:00:00+00:00|Bia\norigin/HEAD|c3|2026-12-02T10:00:00+00:00|Z\n";
        var r = GitService.Parse(raw, "hotfix/X");
        Assert.Equal(["hotfix/X", "old"], r.Select(b => b.Name));
        Assert.True(r[0].IsCurrent);
        Assert.False(r[1].IsCurrent);
    }
}
