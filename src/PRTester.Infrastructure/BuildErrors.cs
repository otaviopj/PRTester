using System.Text.RegularExpressions;

namespace PRTester.Infrastructure;

/// <summary>Erro resumido. <c>Machine</c> = falta algo nesta máquina/ambiente; falso = problema no código do branch.</summary>
public sealed record BuildError(string? Code, string Message, string? File, int? Line, string? Project, bool Machine, string? Hint, string? Url, string? Command);

public static partial class BuildErrors
{
    private sealed record Advice(bool Machine, string Hint, string? Url = null, string? Command = null);

    private static readonly Dictionary<string, Advice> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MSB3644"] = new(true, "Falta o Developer Pack da versão do .NET Framework usada pelo projeto.", RequirementsService.DevPackUrl, RequirementsService.DevPackCommand),
        ["MSB4019"] = new(true, "Falta um componente do Visual Studio (em projeto web: workload \"ASP.NET e desenvolvimento Web\").", RequirementsService.BuildToolsUrl, RequirementsService.BuildToolsCommand),
        ["MSB4236"] = new(true, "SDK do .NET pedido pelo projeto não encontrado.", RequirementsService.SdkUrl, RequirementsService.SdkCommand),
        ["NETSDK1045"] = new(true, "O projeto pede um .NET SDK mais novo que o instalado.", RequirementsService.SdkUrl, RequirementsService.SdkCommand),
        ["NU1101"] = new(true, "Pacote NuGet não encontrado: confira VPN e feed privado configurado."),
        ["NU1102"] = new(true, "Versão do pacote NuGet não encontrada: confira VPN e feed privado."),
        ["NU1301"] = new(true, "Sem acesso à origem de pacotes NuGet: confira rede, VPN e credencial do feed."),
        ["MSB3021"] = new(true, "Arquivo em uso: feche o app que está rodando (Parar tudo) e teste de novo."),
        ["MSB3027"] = new(true, "Arquivo em uso: feche o app que está rodando (Parar tudo) e teste de novo."),
        ["CS1566"] = new(true, "Falha ao embutir recurso: confira memória disponível e se o arquivo existe."),
        ["CS0246"] = new(false, "Tipo ou namespace não encontrado: referência ou pacote faltando no branch (ou restore incompleto)."),
        ["CS0234"] = new(false, "Tipo ou namespace não encontrado: referência ou pacote faltando no branch (ou restore incompleto)."),
    };

    public static string? Code(string line) => LineRx().Match(line) is { Success: true } m ? Value(m, "code") : null;

    public static IReadOnlyList<BuildError> Parse(IEnumerable<string> lines, Func<string, string> sanitize)
    {
        var found = new List<BuildError>();
        foreach (var line in lines)
        {
            var m = LineRx().Match(line);
            if (!m.Success) continue;
            var code = Value(m, "code");
            var advice = code is null ? null : Known.GetValueOrDefault(code);
            // Erro de compilador C#/VB sem regra específica é do código; o resto fica sem classificação de máquina.
            var origin = Value(m, "origin");
            var file = origin is null || origin is "MSBUILD" or "CSC" ? null : sanitize(origin);
            var project = Value(m, "proj") is { } p ? Path.GetFileNameWithoutExtension(p) : null;
            var error = new BuildError(code, sanitize(m.Groups["msg"].Value), file,
                int.TryParse(m.Groups["line"].Value, out var n) ? n : null, project,
                advice?.Machine ?? false, advice?.Hint, advice?.Url, advice?.Command);
            if (!found.Contains(error)) found.Add(error);
        }
        return found;
    }

    private static string? Value(Match m, string group) => m.Groups[group] is { Success: true, Value.Length: > 0 } g ? g.Value.Trim() : null;

    [GeneratedRegex(@"^\s*(?:\d+>)?(?:(?<origin>.*?)(?:\((?<line>\d+)[\d,\-]*\))?\s*:\s*)?(?:fatal )?error(?:\s+(?<code>[A-Z]+\d+))?\s*:\s*(?<msg>.*?)(?:\s*\[(?<proj>[^\]]+)\])?\s*$")]
    private static partial Regex LineRx();
}
