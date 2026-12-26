using System.Text.RegularExpressions;

namespace PRTester.Tests;

/// <summary>Todo "?" da tela precisa de um tópico "## Título" no manual.</summary>
public sealed class ManualTests
{
    [Fact]
    public void Todo_botao_de_ajuda_tem_topico_no_manual()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "PRTester.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var titles = File.ReadLines(Path.Combine(root.FullName, "docs", "02-manual-uso-local.md"))
            .Where(l => l.StartsWith("## ")).Select(l => l[3..].Trim()).ToList();
        var topics = Directory.GetFiles(Path.Combine(root.FullName, "web", "src"), "*.tsx")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "<HelpTip topic=\"([^\"]+)\"").Select(m => m.Groups[1].Value))
            .Distinct().ToList();

        Assert.NotEmpty(topics);
        Assert.Empty(topics.Except(titles));
        Assert.Equal(titles.Count, titles.Distinct().Count());
    }
}
