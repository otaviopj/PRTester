using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

/// <summary>Candidato achado na dll enviada.</summary>
public sealed record CipherCandidate(string Type, string EncryptMethod, string DecryptMethod, string[] KeyFields);
/// <summary>Configuração para a tela: a chave nunca volta.</summary>
public sealed record CipherView(CipherConfig? Config, bool HasKey, string? UploadedDll);

/// <summary>
/// Onde está a rotina de cifra do PROJETO testado. Só nomes (dll, classe, método); chave e algoritmo continuam no projeto.
/// KeyField = campo estático que recebe a chave; KeyLibrary/KeySource = constante ou campo de onde ela é lida (opcionais).
/// </summary>
public sealed record CipherConfig(string Library, string Type, string EncryptMethod, string DecryptMethod, string? KeyField = null, string? KeyLibrary = null, string? KeySource = null, string? Key = null);

/// <summary>Chama a cifra do projeto e testa conexão SQL no Windows PowerShell (.NET Framework). Segredos só por stdin.</summary>
public sealed partial class CipherService(ConfigStore store, WorktreeService worktrees)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private string FilePath => Path.Combine(store.DataRoot, "cipher.json");

    private async Task<Dictionary<string, CipherConfig>> AllAsync(CancellationToken ct) =>
        File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, CipherConfig>>(await File.ReadAllTextAsync(FilePath, ct), Json) ?? [] : [];

    public async Task<CipherConfig?> GetAsync(string repoId, CancellationToken ct) => (await AllAsync(ct)).GetValueOrDefault(repoId);

    private string UploadDir(string repoId) => Path.Combine(store.DataRoot, "cipher", repoId);

    private string? Uploaded(string repoId) =>
        Directory.Exists(UploadDir(repoId)) ? Directory.EnumerateFiles(UploadDir(repoId), "*.dll").FirstOrDefault() : null;

    public async Task<CipherView> ViewAsync(string repoId, CancellationToken ct)
    {
        var config = await GetAsync(repoId, ct);
        return new(config is null ? null : config with { Key = null }, config?.Key is not null, Path.GetFileName(Uploaded(repoId)));
    }

    /// <summary>Guarda a dll enviada só neste PC (fora do repositório e do backup) e procura as rotinas nela.</summary>
    public async Task<IReadOnlyList<CipherCandidate>> UploadAsync(string repoId, string name, byte[] content, CancellationToken ct)
    {
        if (!LibraryName().IsMatch(name)) throw new InvalidOperationException("Envie um arquivo .dll.");
        if (content.Length is 0 or > MaxDllBytes || content[0] != (byte)'M' || content[1] != (byte)'Z') throw new InvalidOperationException("Arquivo inválido (dll de até 10 MB).");
        var dir = UploadDir(repoId);
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "nova.tmp");
        await File.WriteAllBytesAsync(temp, content, ct);
        try
        {
            var found = JsonSerializer.Deserialize<List<CipherCandidate>>(
                await ExecuteAsync(JsonSerializer.Serialize(new { action = "inspect", lib = temp }), ct), Json) ?? [];
            foreach (var old in Directory.EnumerateFiles(dir, "*.dll")) File.Delete(old);
            File.Move(temp, Path.Combine(dir, name), true);
            return found;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Salva a configuração. Key chega em texto e é protegida; vazia mantém a anterior; null na config apaga tudo.</summary>
    public async Task SaveAsync(string repoId, CipherConfig? config, CancellationToken ct)
    {
        var all = await AllAsync(ct);
        if (config is null)
        {
            all.Remove(repoId);
            if (Directory.Exists(UploadDir(repoId))) Directory.Delete(UploadDir(repoId), true);
        }
        else
        {
            var key = string.IsNullOrEmpty(config.Key) ? all.GetValueOrDefault(repoId)?.Key : ProfileStore.Protect(config.Key);
            // Chave digitada substitui a lida de outra dll.
            if (!string.IsNullOrEmpty(config.Key)) config = config with { KeyLibrary = null, KeySource = null };
            else if (!string.IsNullOrEmpty(config.KeySource)) key = null;
            config = config with { Key = key };
            Validate(config);
            all[repoId] = config;
        }
        Directory.CreateDirectory(store.DataRoot);
        await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(all, Json), ct);
    }

    public static void Validate(CipherConfig c)
    {
        foreach (var lib in new[] { c.Library, c.KeyLibrary })
            if (!string.IsNullOrEmpty(lib) && !LibraryName().IsMatch(lib)) throw new InvalidOperationException("Informe só o nome do arquivo .dll (sem pasta).");
        if (string.IsNullOrEmpty(c.Library)) throw new InvalidOperationException("Informe a dll da cifra.");
        if (new[] { c.Type, c.EncryptMethod, c.DecryptMethod }.Any(n => string.IsNullOrEmpty(n) || !MemberName().IsMatch(n)))
            throw new InvalidOperationException("Informe a classe e os métodos de cifrar e decifrar.");
        if (new[] { c.KeyField, c.KeySource }.Any(n => !string.IsNullOrEmpty(n) && !MemberName().IsMatch(n!)))
            throw new InvalidOperationException("Campo de chave inválido (use Namespace.Classe.campo).");
        if (string.IsNullOrEmpty(c.KeySource) != string.IsNullOrEmpty(c.KeyLibrary) || (!string.IsNullOrEmpty(c.KeySource) && string.IsNullOrEmpty(c.KeyField)))
            throw new InvalidOperationException("Para definir a chave, preencha o campo que a recebe, a dll e o campo de origem.");
    }

    public async Task<string> EncryptAsync(string repoId, string plain, CancellationToken ct) =>
        await RunAsync(await ResolveAsync(repoId, ct) ?? throw new InvalidOperationException("Configure a cifra do projeto em Ajustes."), "encrypt", plain, null, ct);

    /// <summary>Abre a conexão com o perfil. Com cifra configurada, a senha é decifrada antes. Devolve a descrição do servidor.</summary>
    public async Task<string> TestConnectionAsync(string? repoId, DbProfile p, CancellationToken ct)
    {
        var cipher = repoId is null ? null : await ResolveAsync(repoId, ct);
        return await RunAsync(cipher, "connect", ProfileStore.Unprotect(p.SenhaProtegida), p, ct);
    }

    private sealed record Resolved(CipherConfig Config, string Library, string? KeyLibrary);

    private async Task<Resolved?> ResolveAsync(string repoId, CancellationToken ct)
    {
        if (await GetAsync(repoId, ct) is not { } config) return null;
        var repo = (await store.LoadAsync(ct)).Repos.FirstOrDefault(r => r.Id == repoId) ?? throw new InvalidOperationException("Repositório não cadastrado.");
        string Find(string name)
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
            return new[] { worktrees.PathFor(repoId), repo.SourcePath }.Where(Directory.Exists)
                .Select(root => Directory.EnumerateFiles(root, name, options).Where(f => f.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault())
                .FirstOrDefault(f => f is not null)
                ?? throw new InvalidOperationException($"{name} não encontrada compilada. Rode um teste (ou compile no seu clone) e tente de novo.");
        }
        // A dll enviada vale antes da compilada no projeto.
        var uploaded = Uploaded(repoId);
        var library = uploaded is not null && Path.GetFileName(uploaded).Equals(config.Library, StringComparison.OrdinalIgnoreCase) ? uploaded : Find(config.Library);
        return new(config, library, string.IsNullOrEmpty(config.KeyLibrary) ? null : Find(config.KeyLibrary));
    }

    private Task<string> RunAsync(Resolved? cipher, string action, string secret, DbProfile? p, CancellationToken ct)
    {
        var input = JsonSerializer.Serialize(new
        {
            action, secret,
            lib = cipher?.Library, keyLib = cipher?.KeyLibrary,
            type = cipher?.Config.Type, encrypt = cipher?.Config.EncryptMethod, decrypt = cipher?.Config.DecryptMethod,
            keyField = cipher?.Config.KeyField, keySource = cipher?.Config.KeySource,
            key = cipher?.Config.Key is { } k ? ProfileStore.Unprotect(k) : null,
            server = p?.Instancia, database = p?.Banco, user = p?.Usuario,
        });
        return ExecuteAsync(input, ct);
    }

    private async Task<string> ExecuteAsync(string input, CancellationToken ct)
    {
        Directory.CreateDirectory(store.DataRoot);
        var script = Path.Combine(store.DataRoot, "cipher.ps1");
        await File.WriteAllTextAsync(script, Script, ct);
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell não iniciou.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        // base64 nos dois sentidos: independe da página de código do console.
        await process.StandardInput.WriteLineAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(input)));
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        _ = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); throw new InvalidOperationException("Tempo esgotado."); }
        var line = (await output).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("OK:") || l.StartsWith("ERR:"))
            ?? throw new InvalidOperationException("A rotina não respondeu.");
        var value = Encoding.UTF8.GetString(Convert.FromBase64String(line[(line.IndexOf(':') + 1)..]));
        return line.StartsWith("OK:") ? value : throw new InvalidOperationException(value);
    }

    private const string Script = """
        $ErrorActionPreference = 'Stop'
        function Out-Result($tag, $text) { Write-Output ($tag + ':' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$text))) }
        try {
          $in = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadLine())) | ConvertFrom-Json
          $flags = [Reflection.BindingFlags]'Public,NonPublic,Static,FlattenHierarchy'
          function Get-Member-Field($asm, $full) {
            $i = $full.LastIndexOf('.')
            $type = $asm.GetType($full.Substring(0, $i), $true)
            $field = $type.GetField($full.Substring($i + 1), $flags)
            if ($null -eq $field) { throw "Campo $full nao encontrado." }
            $field
          }
          if ($in.action -eq 'inspect') {
            # Carrega por bytes: não trava o arquivo. Só lê nomes; nada da dll é chamado.
            $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($in.lib))
            $found = @(foreach ($t in $asm.GetExportedTypes()) {
              $methods = $t.GetMethods([Reflection.BindingFlags]'Public,Instance,Static,DeclaredOnly') | Where-Object {
                $p = $_.GetParameters()
                $_.ReturnType -eq [string] -and $p.Count -in 1, 2 -and -not ($p | Where-Object { $_.ParameterType -ne [string] }) }
              $dec = @($methods | Where-Object Name -match 'decrypt|decript|descript|decifr')[0]
              $cyp = @($methods | Where-Object { $_.Name -match 'encrypt|encript|cifr|criptograf' -and $_.Name -notmatch 'decrypt|decript|descript|decifr' })[0]
              if ($dec -and $cyp) {
                $keys = @(foreach ($k in $asm.GetExportedTypes()) { $k.GetFields([Reflection.BindingFlags]'Public,Static') |
                  Where-Object { $_.FieldType -eq [string] -and -not $_.IsLiteral -and $_.Name -match 'key|chave|secret|senha' } | ForEach-Object { "$($k.FullName).$($_.Name)" } })
                @{ type = $t.FullName; encryptMethod = $cyp.Name; decryptMethod = $dec.Name; keyFields = $keys }
              }
            })
            Out-Result 'OK' (ConvertTo-Json -InputObject $found -Depth 4 -Compress)
            return
          }
          $secret = $in.secret
          if ($in.lib) {
            $asm = [Reflection.Assembly]::LoadFrom($in.lib)
            if ($in.keySource) {
              $source = Get-Member-Field ([Reflection.Assembly]::LoadFrom($in.keyLib)) $in.keySource
              $key = if ($source.IsLiteral) { $source.GetRawConstantValue() } else { $source.GetValue($null) }
              (Get-Member-Field $asm $in.keyField).SetValue($null, $key)
            } elseif ($in.key -and $in.keyField) {
              (Get-Member-Field $asm $in.keyField).SetValue($null, $in.key)
            }
            $name = if ($in.action -eq 'encrypt') { $in.encrypt } else { $in.decrypt }
            $type = $asm.GetType($in.type, $true)
            $method = $type.GetMethod($name, [Type[]]@([string]))
            $arguments = [object[]]@($secret)
            if ($null -eq $method) {
              # Rotinas que recebem a chave como segundo parâmetro.
              $method = $type.GetMethod($name, [Type[]]@([string], [string]))
              if ($null -eq $method -or -not $in.key) { throw "Metodo $name(string) nao encontrado (ou falta a chave)." }
              $arguments = [object[]]@($secret, [string]$in.key)
            }
            $target = if ($method.IsStatic) { $null } else { [Activator]::CreateInstance($type) }
            $secret = [string]$method.Invoke($target, $arguments)
          }
          if ($in.action -eq 'encrypt') { Out-Result 'OK' $secret; return }
          $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
          $b['Data Source'] = $in.server; $b['Initial Catalog'] = $in.database; $b['Connect Timeout'] = 15
          if ($in.user) { $b['User ID'] = $in.user; $b['Password'] = $secret } else { $b['Integrated Security'] = $true }
          $c = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
          try { $c.Open(); Out-Result 'OK' "Conectou em $($in.database) (SQL Server $($c.ServerVersion))." } finally { $c.Dispose() }
        } catch {
          $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }
          Out-Result 'ERR' $e.Message
        }
        """;

    private const int MaxDllBytes = 10 * 1024 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9._ -]+\.dll$", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.+]*$")]
    private static partial Regex MemberName();
}
