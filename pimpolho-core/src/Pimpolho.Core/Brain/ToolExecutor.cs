using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Safety;

namespace Pimpolho.Core.Brain;

/// <summary>Resultado de uma chamada de ferramenta, como volta pro modelo.</summary>
public sealed record ToolOutcome(string Text, bool IsError);

/// <summary>
/// O "portão": toda ferramenta que o cérebro pede passa por aqui antes de
/// virar ação. Valida os argumentos contra o schema (mesmo com strict ligado
/// na API — defesa em profundidade) e aplica o nível de segurança:
/// VERDE executa, AMARELO pede confirmação na tela, VERMELHO é recusado.
/// </summary>
public sealed class ToolExecutor(ToolCatalog catalog, ILogger<ToolExecutor>? logger = null)
{
    public async Task<ToolOutcome> ExecuteAsync(
        string name, IReadOnlyDictionary<string, JsonElement> input, IActionSink sink, CancellationToken ct)
    {
        var tool = catalog.Find(name);
        if (tool is null)
            return new ToolOutcome($"Ferramenta desconhecida: {name}.", true);

        var args = new JsonObject();
        foreach (var (key, value) in input)
            args[key] = JsonNode.Parse(value.GetRawText());

        var problem = SchemaCheck.Validate(tool.Schema, args);
        if (problem is not null)
        {
            logger?.LogWarning("Argumentos inválidos para {Tool}: {Problem}", name, problem);
            return new ToolOutcome($"Argumentos inválidos: {problem}", true);
        }

        switch (tool.Level)
        {
            case ToolLevel.Vermelho:
                logger?.LogWarning("Ferramenta VERMELHA recusada: {Tool}", name);
                return new ToolOutcome(
                    "Recusado: ação de nível VERMELHO não pode ser feita por conversa. Explique isso ao usuário.", true);

            case ToolLevel.Amarelo:
                var summary = DescribeForConfirmation(args);
                var approved = await sink.RequestConfirmationAsync(tool.ConfirmTitle ?? $"Permitir {name}?", summary, ct);
                if (!approved)
                {
                    logger?.LogInformation("Usuário não confirmou {Tool}", name);
                    return new ToolOutcome("O usuário não confirmou (recusou ou não respondeu). Não faça a ação.", true);
                }
                break;
        }

        try
        {
            var result = await tool.Handler(args, sink, ct);
            return new ToolOutcome(result, false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Erro executando {Tool}", name);
            return new ToolOutcome($"Falhou: {ex.Message}", true);
        }
    }

    private static string DescribeForConfirmation(JsonObject args) =>
        string.Join("\n", args.Select(kv => $"{kv.Key}: {kv.Value}"));
}

/// <summary>Validador mínimo pro subconjunto de JSON Schema que o catálogo usa.</summary>
public static class SchemaCheck
{
    public static string? Validate(JsonObject schema, JsonObject args)
    {
        var properties = schema["properties"]?.AsObject() ?? new JsonObject();

        foreach (var required in schema["required"]?.AsArray() ?? [])
        {
            var key = required!.GetValue<string>();
            if (args[key] is null)
                return $"falta '{key}'";
        }

        foreach (var (key, value) in args)
        {
            if (properties[key] is not JsonObject prop)
                return $"campo inesperado '{key}'";
            var problem = ValidateValue(key, prop, value);
            if (problem is not null)
                return problem;
        }
        return null;
    }

    private static string? ValidateValue(string key, JsonObject prop, JsonNode? value)
    {
        var type = prop["type"]?.GetValue<string>();
        if (value is not JsonValue v)
            return $"'{key}' com formato errado";

        if (type == "string")
        {
            if (!v.TryGetValue<string>(out var s))
                return $"'{key}' deveria ser texto";
            if (prop["maxLength"] is JsonNode max && s.Length > max.GetValue<int>())
                return $"'{key}' passa de {max.GetValue<int>()} caracteres";
            if (prop["enum"] is JsonArray options && options.All(o => o!.GetValue<string>() != s))
                return $"'{key}' = '{s}' não é uma opção válida";
            return null;
        }

        if (type == "number")
        {
            if (!v.TryGetValue<double>(out var n))
                return $"'{key}' deveria ser número";
            if (prop["minimum"] is JsonNode min && n < min.GetValue<double>())
                return $"'{key}' abaixo de {min}";
            if (prop["maximum"] is JsonNode maxN && n > maxN.GetValue<double>())
                return $"'{key}' acima de {maxN}";
            return null;
        }

        return null;
    }
}
