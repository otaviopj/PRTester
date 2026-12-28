namespace PRTester.Domain;

/// <summary>Repositório cadastrado. SourcePath = clone do usuário (somente leitura); MirrorPath = espelho próprio da ferramenta.</summary>
public sealed record RepoConfig(string Id, string Name, string Url, string SourcePath, string MirrorPath, List<string>? Projects = null, List<string>? Hidden = null)
{
    /// <summary>Ocultos válidos: só nomes da lista e nunca todos (tem que sobrar pelo menos um visível).</summary>
    public static List<string> KeepOneVisible(IReadOnlyList<string> projects, IEnumerable<string>? hidden)
    {
        var valid = projects.Intersect(hidden ?? []).ToList();
        return valid.Count < projects.Count ? valid : [];
    }
}

/// <summary>Projects = nomes dos .csproj que o tester costuma executar (editável pelo usuário; nada fixo no código).</summary>
public sealed record AppConfig(List<RepoConfig> Repos, string? LastRepoId, string? LastBranch, string DefaultCloneRoot, List<string>? Projects = null)
{
    public static AppConfig CreateDefault() => new([], null, null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Repos"), []);
}
