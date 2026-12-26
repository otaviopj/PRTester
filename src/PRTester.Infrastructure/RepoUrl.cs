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

    public static string NameFrom(string url) => Safe(Normalize(url).Split('/').Last());

    /// <summary>
    /// Id (nome de pasta) único: mantém o do cadastro existente; repos homônimos de donos diferentes viram "dono-nome".
    /// </summary>
    public static string IdFor(string url, IReadOnlyList<PRTester.Domain.RepoConfig> existing)
    {
        var wanted = Normalize(url);
        if (existing.FirstOrDefault(r => Normalize(r.Url) == wanted) is { } same) return same.Id;
        bool Taken(string id) => existing.Any(r => Same(r.Id, id) || Same(r.Id, id + "-merge") || Same(r.Id + "-merge", id));
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        var name = NameFrom(url);
        if (!Taken(name)) return name;
        var parts = wanted.Split('/');
        var owned = parts.Length > 1 ? Safe(parts[^2]) + "-" + name : name;
        var candidate = owned;
        for (var i = 2; Taken(candidate); i++) candidate = $"{owned}-{i}";
        return candidate;
    }

    /// <summary>Pasta sugerida para clonar: "nome" ou, se já houver outro conteúdo lá, "dono-nome".</summary>
    public static string CloneFolderFor(string url, string root)
    {
        var folder = Path.Combine(root, NameFrom(url));
        if (!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()) return folder;
        var parts = Normalize(url).Split('/');
        return parts.Length > 1 ? Path.Combine(root, Safe(parts[^2]) + "-" + NameFrom(url)) : folder;
    }

    private static string Safe(string s)
    {
        var clean = Regex.Replace(s, @"[^A-Za-z0-9._-]", "-").Trim('.', '-');
        return clean.Length > 0 ? clean : "repo";
    }

    [GeneratedRegex(@"^[^@/]+@([^:/]+):(.+)$")]
    private static partial Regex ScpLike();
}
