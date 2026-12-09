using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pimpolho.Core.Tasks;

public static class ProjectStatus
{
    public const string Pending = "aguardando_agente";
    public const string Running = "em_andamento";
    public const string PullRequest = "pr_aberto";
    public const string LocalReady = "pronto_local";
    public const string Published = "repo_criado";
    public const string Failed = "falhou";
    /// <summary>Pull request aplicado (merge) pelo próprio Pimpolho, a pedido do dono.</summary>
    public const string Applied = "aplicado";
    /// <summary>Pull request fechado no GitHub sem aplicar (sai do painel de alertas).</summary>
    public const string Closed = "fechado";
}

/// <summary>Um pedido de projeto. Fica salvo como JSON em {DataDir}/projetos/{Id}.json.</summary>
public sealed record ProjectRequest
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    /// <summary>Apelido de um repositório configurado, ou null pra projeto novo.</summary>
    public string? Repo { get; init; }
    public string Status { get; init; } = ProjectStatus.Pending;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; init; } = DateTime.UtcNow;
    public string? Branch { get; init; }
    public string? PrUrl { get; init; }
    /// <summary>Projeto novo publicado como repositório privado no GitHub.</summary>
    public string? RepoUrl { get; init; }
    public string? LocalPath { get; init; }
    public string? Summary { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// Fila de pedidos de projeto ("Pimpolho, desenvolve X"). Um arquivo por
/// pedido, gravado de forma atômica — dá pra abrir e ler (ou corrigir) na mão.
/// </summary>
public sealed partial class ProjectQueue(string directory)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly SemaphoreSlim _lock = new(1, 1);

    public string Directory { get; } = directory;

    public async Task<string> EnqueueAsync(string title, string description, CancellationToken ct, string? repo = null)
    {
        var request = new ProjectRequest
        {
            Id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Slug(title)}",
            Title = title,
            Description = description,
            Repo = string.IsNullOrWhiteSpace(repo) || repo == "novo" ? null : repo,
        };
        await SaveAsync(request, ct);
        return request.Id;
    }

    public async Task SaveAsync(ProjectRequest request, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var path = Path.Combine(Directory, request.Id + ".json");
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(request with { UpdatedAt = DateTime.UtcNow }, JsonOptions), ct);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Todos os pedidos, do mais antigo pro mais novo. Arquivos ilegíveis são ignorados.</summary>
    public async Task<List<ProjectRequest>> ListAsync(CancellationToken ct)
    {
        var result = new List<ProjectRequest>();
        if (!System.IO.Directory.Exists(Directory)) return result;
        foreach (var file in System.IO.Directory.GetFiles(Directory, "*.json").Order())
        {
            try
            {
                var request = JsonSerializer.Deserialize<ProjectRequest>(await File.ReadAllTextAsync(file, ct), JsonOptions);
                if (request is not null) result.Add(request);
            }
            catch (JsonException)
            {
            }
        }
        return result;
    }

    public static string Slug(string text)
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
