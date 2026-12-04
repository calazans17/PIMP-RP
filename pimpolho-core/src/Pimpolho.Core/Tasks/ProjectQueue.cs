using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pimpolho.Core.Tasks;

/// <summary>
/// Fila de pedidos de projeto ("Pimpolho, desenvolve X"). Cada pedido vira um
/// JSON em {DataDir}/projetos/. Na próxima sprint, o agente do PC lê essa fila,
/// roda o Claude Code num branch e abre um pull request pro usuário aprovar.
/// </summary>
public sealed partial class ProjectQueue(string directory)
{
    public string Directory { get; } = directory;

    public async Task<string> EnqueueAsync(string title, string description, CancellationToken ct)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Slug(title)}";
        var entry = new
        {
            id,
            title,
            description,
            status = "aguardando_agente",
            created_at = DateTime.UtcNow,
        };
        var path = Path.Combine(Directory, id + ".json");
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true }), ct);
        File.Move(tmp, path, overwrite: true);
        return id;
    }

    private static string Slug(string text)
    {
        var normalized = text.Normalize(System.Text.NormalizationForm.FormD);
        var ascii = new string(normalized.Where(c =>
            System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        var slug = NonAlnum().Replace(ascii.ToLowerInvariant(), "-").Trim('-');
        return slug.Length == 0 ? "projeto" : slug[..Math.Min(slug.Length, 40)].TrimEnd('-');
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlnum();
}
