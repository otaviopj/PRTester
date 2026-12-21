namespace PRTester.Domain;

public sealed record BranchInfo(string Name, string Sha, DateTimeOffset LastCommit, string Author, bool IsCurrent, bool LocalOnly = false);
