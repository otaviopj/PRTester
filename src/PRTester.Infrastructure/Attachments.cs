namespace PRTester.Infrastructure;

public sealed record ImageFile(string Name, string Mime, byte[] Bytes);

/// <summary>Imagens do comentário. O tipo é decidido pelo conteúdo e o nome é nosso: nada que veio da tela vira caminho.</summary>
public static class Attachments
{
    public const int MaxImages = 5;
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxTotalBytes = 20 * 1024 * 1024;

    public static IReadOnlyList<ImageFile> Decode(IReadOnlyList<string>? base64, DateTimeOffset now)
    {
        if (base64 is null || base64.Count == 0) return [];
        if (base64.Count > MaxImages) throw new InvalidOperationException($"No máximo {MaxImages} imagens por comentário.");
        var list = new List<ImageFile>();
        foreach (var data in base64)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(data); }
            catch (FormatException) { throw new InvalidOperationException("Imagem inválida."); }
            var (ext, mime) = bytes switch
            {
                [0x89, 0x50, 0x4E, 0x47, ..] => ("png", "image/png"),
                [0xFF, 0xD8, 0xFF, ..] => ("jpg", "image/jpeg"),
                [0x47, 0x49, 0x46, 0x38, ..] => ("gif", "image/gif"),
                _ => throw new InvalidOperationException("Só imagens PNG, JPG ou GIF."),
            };
            if (bytes.Length > MaxBytes) throw new InvalidOperationException("Cada imagem pode ter até 10 MB.");
            list.Add(new ImageFile($"prtester-{now:yyyyMMdd-HHmmss}-{list.Count + 1}.{ext}", mime, bytes));
        }
        if (list.Sum(i => (long)i.Bytes.Length) > MaxTotalBytes) throw new InvalidOperationException("As imagens somam mais de 20 MB.");
        return list;
    }
}
