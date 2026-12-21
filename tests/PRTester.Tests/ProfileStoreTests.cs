using PRTester.Infrastructure;

namespace PRTester.Tests;

public class ProfileStoreTests
{
    [Fact]
    public void Dpapi_ida_e_volta_e_nao_guarda_texto_puro()
    {
        var p = ProfileStore.Protect("segredo123");
        Assert.DoesNotContain("segredo123", p);
        Assert.Equal("segredo123", ProfileStore.Unprotect(p));
    }

    [Fact]
    public void Overlay_troca_so_os_campos_de_conexao()
    {
        var f = Path.Combine(Path.GetTempPath(), "st-" + Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(f, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Produtos><Produto><SystemID>X</SystemID><InstanciaSQL>velho</InstanciaSQL><Banco>b</Banco><UsuarioDB>u</UsuarioDB><SenhaDB>s</SenhaDB></Produto></Produtos>");
        try
        {
            var prof = new DbProfile("1", "Local", "Local", "(local)\\SQLEXPRESS", "test_db", "sa", ProfileStore.Protect("novaSenha"));
            ProfileStore.ApplyOverlay(f, prof);
            var xml = File.ReadAllText(f);
            Assert.Contains("<InstanciaSQL>(local)\\SQLEXPRESS</InstanciaSQL>", xml);
            Assert.Contains("<Banco>test_db</Banco>", xml);
            Assert.Contains("<SenhaDB>novaSenha</SenhaDB>", xml);
            Assert.Contains("<SystemID>X</SystemID>", xml);
        }
        finally { File.Delete(f); }
    }
}
