using System.Xml.Linq;

namespace PRTester.Infrastructure;

public sealed record ConexaoEntry(string File, int Index, string Instancia, string Banco, string Usuario, string Senha);

/// <summary>Lê os &lt;Produto&gt; dos Conexao.xml de um clone, sem alterar nada.</summary>
public static class ConexaoImport
{
    public static IReadOnlyList<ConexaoEntry> List(string root)
    {
        if (!Directory.Exists(root)) return [];
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        var list = new List<ConexaoEntry>();
        string[] skip = ["packages", "node_modules", "obj", ".git"];
        foreach (var file in Directory.EnumerateFiles(root, "Conexao.xml", options))
        {
            var relative = Path.GetRelativePath(root, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(p => skip.Contains(p, StringComparer.OrdinalIgnoreCase))) continue;
            try
            {
                var index = 0;
                foreach (var p in XDocument.Load(file).Descendants("Produto"))
                {
                    string V(string n) => p.Element(n)?.Value.Trim() ?? "";
                    if (V("InstanciaSQL").Length > 0 && V("Banco").Length > 0)
                        list.Add(new(relative, index, V("InstanciaSQL"), V("Banco"), V("UsuarioDB"), V("SenhaDB")));
                    index++;
                }
            }
            catch (Exception e) when (e is System.Xml.XmlException or IOException) { }
        }
        // Mesma conexão repetida em várias pastas aparece uma vez.
        return [.. list.DistinctBy(e => (e.Instancia.ToUpperInvariant(), e.Banco.ToUpperInvariant(), e.Usuario, e.Senha))];
    }
}
