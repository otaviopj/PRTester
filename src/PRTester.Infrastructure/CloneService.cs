using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

public sealed record CloneJob(string Id, string Url, string Folder, string State, int? Percent, string Message);

/// <summary>Primeiro checkout: git clone --progress em segundo plano, com checagem de espaço.</summary>
public sealed partial class CloneService
{
    public const long MinFreeBytes = 3L * 1024 * 1024 * 1024; // clone ~1,4 GB + folga
    private readonly ConcurrentDictionary<string, CloneJob> _jobs = new();

    public CloneJob? Get(string id) => _jobs.GetValueOrDefault(id);

    public static long FreeBytes(string folder)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? throw new InvalidOperationException("Pasta inválida.");
        return new DriveInfo(root).AvailableFreeSpace;
    }

    public CloneJob Start(string url, string folder)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new InvalidOperationException("URL inválida (use https://...).");
        folder = Path.GetFullPath(folder);
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException("A pasta de destino já existe e não está vazia.");
        var free = FreeBytes(folder);
        if (free < MinFreeBytes)
            throw new InvalidOperationException($"Espaço insuficiente: {free / 1024 / 1024} MB livres, precisa de ~{MinFreeBytes / 1024 / 1024} MB.");

        var job = new CloneJob(Guid.NewGuid().ToString("N"), url, folder, "running", null, "Iniciando…");
        _jobs[job.Id] = job;
        _ = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
                await GitCli.RunWithProgressAsync(Path.GetDirectoryName(folder)!, line =>
                {
                    var m = PercentRx().Match(line);
                    _jobs[job.Id] = _jobs[job.Id] with { Percent = m.Success ? int.Parse(m.Groups[1].Value) : _jobs[job.Id].Percent, Message = line };
                }, CancellationToken.None, "clone", "--progress", url, folder);
                _jobs[job.Id] = _jobs[job.Id] with { State = "done", Percent = 100, Message = "Clone concluído." };
            }
            catch (Exception e)
            {
                _jobs[job.Id] = _jobs[job.Id] with { State = "error", Message = e.Message };
            }
        });
        return job;
    }

    [GeneratedRegex(@"(\d+)%")]
    private static partial Regex PercentRx();
}
