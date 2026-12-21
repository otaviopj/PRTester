using PRTester.Domain;

namespace PRTester.Application;

public interface IGitService
{
    Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string repoPath, CancellationToken ct);

    /// <summary>Branches locais (refs/heads) de um clone, incluindo os que não existem no remoto.</summary>
    Task<IReadOnlyList<BranchInfo>> ListLocalBranchesAsync(string clonePath, CancellationToken ct);
}
