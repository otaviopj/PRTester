namespace PRTester.Domain;

/// <summary>Repositório cadastrado. SourcePath = clone do usuário (somente leitura); MirrorPath = espelho próprio da ferramenta.</summary>
public sealed record RepoConfig(string Id, string Name, string Url, string SourcePath, string MirrorPath, List<string>? Projects = null);

/// <summary>Projects = nomes dos .csproj que o tester costuma executar (editável pelo usuário; nada fixo no código).</summary>
public sealed record AppConfig(List<RepoConfig> Repos, string? LastRepoId, string? LastBranch, string DefaultCloneRoot, List<string>? Projects = null)
{
    public static AppConfig CreateDefault() => new([], null, null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Repos"), []);
}
