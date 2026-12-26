using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace PRTester.Infrastructure;

/// <summary>Perfil de banco. Senha = valor de SenhaDB como no Conexao.xml (já cifrado pelo app); aqui protegido por DPAPI.</summary>
public sealed record DbProfile(string Id, string Name, string Env, string Instancia, string Banco, string Usuario, string SenhaProtegida);

public sealed record DbProfileView(string Id, string Name, string Env, string Instancia, string Banco, string Usuario);

public sealed record DbProfileInput(string? Id, string Name, string Env, string Instancia, string Banco, string Usuario, string? Senha, bool? Encrypt = null, string? RepoId = null);

public sealed class ProfileStore(ConfigStore store)
{
    public static readonly string[] Envs = ["Local", "Teste", "Homologacao", "Producao"];
    private string FilePath => Path.Combine(store.DataRoot, "profiles.json");
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<IReadOnlyList<DbProfile>> ListAsync(CancellationToken ct)
    {
        if (!File.Exists(FilePath)) return [];
        return JsonSerializer.Deserialize<List<DbProfile>>(await File.ReadAllTextAsync(FilePath, ct)) ?? [];
    }

    public async Task<DbProfile?> GetAsync(string id, CancellationToken ct) => (await ListAsync(ct)).FirstOrDefault(p => p.Id == id);

    public async Task<DbProfileView> SaveAsync(DbProfileInput i, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(i.Name) || string.IsNullOrWhiteSpace(i.Instancia) || string.IsNullOrWhiteSpace(i.Banco))
            throw new InvalidOperationException("Nome, instância e banco são obrigatórios.");
        if (!Envs.Contains(i.Env)) throw new InvalidOperationException("Ambiente inválido.");
        await Gate.WaitAsync(ct);
        try
        {
            var all = (await ListAsync(ct)).ToList();
            var old = i.Id is null ? null : all.FirstOrDefault(p => p.Id == i.Id);
            var senha = string.IsNullOrEmpty(i.Senha)
                ? old?.SenhaProtegida ?? throw new InvalidOperationException("Informe a senha (valor de SenhaDB do Conexao.xml).")
                : Protect(i.Senha);
            var p = new DbProfile(old?.Id ?? Guid.NewGuid().ToString("N")[..8], i.Name.Trim(), i.Env, i.Instancia.Trim(), i.Banco.Trim(), i.Usuario.Trim(), senha);
            all.RemoveAll(x => x.Id == p.Id); all.Add(p);
            Directory.CreateDirectory(store.DataRoot);
            var tmp = FilePath + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(all), ct);
            File.Move(tmp, FilePath, true);
            return View(p);
        }
        finally { Gate.Release(); }
    }

    public async Task DeleteAsync(string id, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var all = (await ListAsync(ct)).Where(p => p.Id != id).ToList();
            await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(all), ct);
        }
        finally { Gate.Release(); }
    }

    public static DbProfileView View(DbProfile p) => new(p.Id, p.Name, p.Env, p.Instancia, p.Banco, p.Usuario);

    public static string Protect(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string protectedB64) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedB64), null, DataProtectionScope.CurrentUser));

    /// <summary>Sobrescreve conexão do Conexao.xml (arquivo do worktree; reset do git desfaz no próximo teste).</summary>
    /// <returns>false se o arquivo não existe ou não tem &lt;Produto&gt; (perfil NÃO aplicado).</returns>
    public static bool ApplyOverlay(string conexaoXml, DbProfile p)
    {
        if (!File.Exists(conexaoXml)) return false;
        var doc = XDocument.Load(conexaoXml, LoadOptions.PreserveWhitespace);
        var produtos = doc.Descendants("Produto").ToList();
        if (produtos.Count == 0) return false;
        foreach (var prod in produtos)
        {
            Set(prod, "InstanciaSQL", p.Instancia); Set(prod, "Banco", p.Banco);
            Set(prod, "UsuarioDB", p.Usuario); Set(prod, "SenhaDB", Unprotect(p.SenhaProtegida));
        }
        File.WriteAllText(conexaoXml, doc.Declaration + Environment.NewLine + doc.Root, new UTF8Encoding(false));
        return true;
    }

    private static void Set(XElement parent, string name, string value)
    {
        var e = parent.Element(name);
        if (e is null) parent.Add(new XElement(name, value)); else e.Value = value;
    }
}
