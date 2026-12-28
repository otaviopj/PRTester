using System.Text.Json;

namespace PRTester.Infrastructure;

public sealed record HistoryEntry(string Id, DateTimeOffset At, string RepoId, string Branch, string Sha, string? Target, string[] Projects, string Outcome, double Seconds, string Report,
    string? FullSha = null, string? FullTargetSha = null, bool Merged = false, DateTimeOffset? ApprovedAt = null, DateTimeOffset? AcceptedAt = null);

/// <summary>Últimos testes em history.json. Guarda o relatório já sanitizado; falha de disco não derruba o teste.</summary>
public sealed class HistoryStore(ConfigStore store)
{
    public const int Max = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string FilePath => Path.Combine(store.DataRoot, "history.json");

    public async Task<IReadOnlyList<HistoryEntry>> ListAsync(CancellationToken ct)
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            await using var s = File.OpenRead(FilePath);
            return await JsonSerializer.DeserializeAsync<List<HistoryEntry>>(s, Json, ct) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException) { return []; }
    }

    public async Task AddAsync(HistoryEntry entry, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await SaveAsync([entry, .. await ListAsync(ct)], ct);
        }
        finally { _gate.Release(); }
    }

    public Task<HistoryEntry?> SetApprovalAsync(string id, DateTimeOffset? at, CancellationToken ct) =>
        UpdateAsync(id, e => e with { ApprovedAt = at }, ct);

    public async Task<HistoryEntry?> UpdateAsync(string id, Func<HistoryEntry, HistoryEntry> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = (await ListAsync(ct)).ToList();
            var i = list.FindIndex(e => e.Id == id);
            if (i < 0) return null;
            list[i] = change(list[i]);
            await SaveAsync(list, ct);
            return list[i];
        }
        finally { _gate.Release(); }
    }

    private async Task SaveAsync(IEnumerable<HistoryEntry> list, CancellationToken ct)
    {
        Directory.CreateDirectory(store.DataRoot);
        var tmp = FilePath + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(list.Take(Max), Json), ct);
        File.Move(tmp, FilePath, overwrite: true);
    }
}
