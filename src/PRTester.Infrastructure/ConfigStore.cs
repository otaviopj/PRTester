using System.Text.Json;
using PRTester.Domain;

namespace PRTester.Infrastructure;

public sealed class ConfigStore(string? dataRoot = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string DataRoot { get; } = dataRoot ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PRTester");

    private string FilePath => Path.Combine(DataRoot, "config.json");

    public async Task<AppConfig> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(FilePath)) return AppConfig.CreateDefault();
        await using var s = File.OpenRead(FilePath);
        return await JsonSerializer.DeserializeAsync<AppConfig>(s, Json, ct) ?? AppConfig.CreateDefault();
    }

    public async Task UpdateAsync(Func<AppConfig, AppConfig> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var next = change(await LoadAsync(ct));
            Directory.CreateDirectory(DataRoot);
            var tmp = FilePath + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(next, Json), ct);
            File.Move(tmp, FilePath, overwrite: true);
        }
        finally { _gate.Release(); }
    }
}
