using System.Xml.Linq;

namespace PRTester.Infrastructure;

public sealed record TestFailure(string Name, string Message);
public sealed record TestSummary(int Total, int Passed, int Failed, IReadOnlyList<TestFailure> Failures, string? Error = null)
{
    public bool Ok => Error is null && Failed == 0;
}

/// <summary>Restore, build e testes: "dotnet" para .NET moderno, MSBuild do Visual Studio para .NET Framework.</summary>
public sealed class ProjectBuilder(string worktree, Action<string> line, CancellationToken ct = default)
{
    private string? _msbuild;

    private async Task<string> MsBuildAsync() => _msbuild ??= await MsBuildLocator.FindAsync(default)
        ?? throw new InvalidOperationException("MSBuild do Visual Studio não encontrado. Veja o Diagnóstico para instalar.");

    private string SolutionDir => $"-p:SolutionDir={worktree}\\";

    private async Task<int> RunAsync(string file, params string[] args)
    {
        try { return await ProcRunner.RunLinesAsync(file, args, worktree, line, ct); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException($"{file} não encontrado. Veja o Diagnóstico para instalar."); }
    }

    public async Task<bool> RestoreAsync(ProjectInfo p)
    {
        if (p.UsesDotnet) return await RunAsync("dotnet", "restore", p.Path, SolutionDir, "--nologo", "-v", "minimal") == 0;
        var msbuild = await MsBuildAsync();
        return await RunAsync(msbuild, p.Path, "/t:Restore", "/p:RestoreRecursive=true", "/p:RestorePackagesConfig=true", SolutionDir, "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)) == 0;
    }

    public async Task<bool> BuildAsync(ProjectInfo p)
    {
        if (p.UsesDotnet) return await RunAsync("dotnet", "build", p.Path, "-c", "Debug", "--no-restore", SolutionDir, "--nologo", "-v", "minimal") == 0;
        var msbuild = await MsBuildAsync();
        return await RunAsync(msbuild, p.Path, "/t:Build", "/p:Configuration=Debug", SolutionDir, "/m", "/v:minimal", "/nologo", MsBuildLocator.VsProp(msbuild)) == 0;
    }

    /// <summary>Caminho da saída do build (dll ou exe), perguntado ao próprio MSBuild.</summary>
    public async Task<string> TargetPathAsync(ProjectInfo p)
    {
        string? found = null;
        void Capture(string l) { if (l.Trim() is { Length: > 0 } t && (t.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) found = t; }
        List<string> args = [p.Path, "-getProperty:TargetPath", "-p:Configuration=Debug", SolutionDir];
        if (p.UsesDotnet)
        {
            if (p.Framework is not null) args.Add($"-p:TargetFramework={p.Framework}");
            await ProcRunner.RunLinesAsync("dotnet", ["msbuild", .. args], worktree, Capture, ct);
        }
        else await ProcRunner.RunLinesAsync(await MsBuildAsync(), args, worktree, Capture, ct);
        return found ?? Path.Combine(Path.GetDirectoryName(p.Path)!, "bin", "Debug", p.Name + ".exe");
    }

    /// <summary>Roda os testes com saída TRX (independe do idioma da máquina).</summary>
    public async Task<TestSummary> TestAsync(ProjectInfo p)
    {
        var results = Path.Combine(Path.GetTempPath(), "prtester-trx-" + Guid.NewGuid().ToString("N"));
        try
        {
            int code;
            if (p.UsesDotnet)
                code = await RunAsync("dotnet", "test", p.Path, "-c", "Debug", "--no-build", "--nologo", "--logger", "trx", "--results-directory", results);
            else
            {
                var dll = await TargetPathAsync(p);
                var vstest = await FindVsTestAsync() ?? throw new InvalidOperationException("vstest.console.exe não encontrado (componente de testes do Visual Studio).");
                code = await RunAsync(vstest, dll, "/Logger:trx", $"/ResultsDirectory:{results}", $"/TestAdapterPath:{Path.GetDirectoryName(dll)}");
            }
            var files = Directory.Exists(results) ? Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories) : [];
            if (files.Length == 0) return new(0, 0, 0, [], $"os testes não geraram resultado (código {code})");
            var summaries = files.Select(f => ParseTrx(XDocument.Load(f))).ToList();
            var sum = new TestSummary(summaries.Sum(s => s.Total), summaries.Sum(s => s.Passed), summaries.Sum(s => s.Failed), [.. summaries.SelectMany(s => s.Failures).Take(30)]);
            return code != 0 && sum.Failed == 0 ? sum with { Error = $"a execução dos testes terminou com código {code}" } : sum;
        }
        finally { if (Directory.Exists(results)) Directory.Delete(results, true); }
    }

    public static TestSummary ParseTrx(XDocument doc)
    {
        var ns = doc.Root!.Name.Namespace;
        var counters = doc.Descendants(ns + "Counters").FirstOrDefault();
        int Count(string n) => (int?)counters?.Attribute(n) ?? 0;
        var failures = doc.Descendants(ns + "UnitTestResult").Where(r => (string?)r.Attribute("outcome") == "Failed")
            .Select(r => new TestFailure((string?)r.Attribute("testName") ?? "?", r.Descendants(ns + "Message").FirstOrDefault()?.Value.Trim().Split('\n')[0].Trim() ?? ""))
            .ToList();
        return new(Count("total"), Count("passed"), Count("failed"), failures);
    }

    private static async Task<string?> FindVsTestAsync()
    {
        var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere)) return null;
        string? found = null;
        await ProcRunner.RunLinesAsync(vswhere, ["-latest", "-products", "*", "-find", @"**\vstest.console.exe"], Path.GetDirectoryName(vswhere)!,
            l => { if (found is null && File.Exists(l.Trim())) found = l.Trim(); }, default);
        return found;
    }
}
