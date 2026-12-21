using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

public static partial class RepoUrl
{
    /// <summary>Normaliza URLs git para comparação (sem credenciais, sem .git, minúsculas, ssh = https).</summary>
    public static string Normalize(string url)
    {
        var u = url.Trim();
        var scp = ScpLike().Match(u);
        if (scp.Success) u = $"https://{scp.Groups[1].Value}/{scp.Groups[2].Value}";
        u = Regex.Replace(u, @"^(ssh|git)://(?:[^@/]+@)?", "https://");
        u = Regex.Replace(u, @"^(https?://)[^@/]+@", "$1");
        u = u.TrimEnd('/');
        if (u.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) u = u[..^4];
        return u.ToLowerInvariant();
    }

    public static string NameFrom(string url) => Normalize(url).Split('/').Last();

    [GeneratedRegex(@"^[^@/]+@([^:/]+):(.+)$")]
    private static partial Regex ScpLike();
}
