using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Pimpolho.Core.Safety;

namespace Pimpolho.Core.Brain;

/// <summary>
/// O cérebro de verdade: Claude via Messages API com tool use. O Claude não
/// executa nada sozinho — ele pede ferramentas, o ToolExecutor (portão) decide
/// e o Godot executa. Laço: pede -> executa ferramentas -> devolve resultados ->
/// até o modelo encerrar o turno ou estourar MaxToolRounds.
/// </summary>
public sealed class ClaudeBrain : IBrain
{
    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly AnthropicClient _client;
    private readonly ToolExecutor _executor;
    private readonly ToolCatalog _catalog;
    private readonly SpendGuard _spend;
    private readonly PimpolhoOptions _options;
    private readonly ILogger _logger;
    private readonly List<BetaMessageParam> _history = [];

    public ClaudeBrain(AnthropicClient client, ToolCatalog catalog, ToolExecutor executor, SpendGuard spend,
        PimpolhoOptions options, ILogger logger)
    {
        _client = client;
        _catalog = catalog;
        _executor = executor;
        _spend = spend;
        _options = options;
        _logger = logger;
    }

    public string Name => "claude";

    public void Reset() => _history.Clear();

    public async Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
    {
        if (!_spend.CanSpend())
        {
            await Say(sink, "Pensei demais hoje e acabou minha energia de pensar. Amanhã eu volto!", ct);
            return;
        }

        // Memória de curto prazo: recomeça a conversa inteira quando fica longa
        // (cortar só o começo quebraria o histórico que a API espera intacto).
        if (_history.Count >= _options.MaxHistoryMessages)
            _history.Clear();

        var turnStart = _history.Count;
        _history.Add(new BetaUserMessageParam { Content = StatusFormatter.Format(turn) });

        var spoke = false;
        for (var round = 0; round < _options.MaxToolRounds; round++)
        {
            BetaMessage response;
            try
            {
                response = await _client.Beta.Messages.Create(BuildParams(), ct);
            }
            catch (AnthropicApiException ex)
            {
                _logger.LogError(ex, "Erro da API do Claude");
                Rollback(turnStart);
                await Say(sink, "Minha cabeça deu um nó agora. Tenta de novo daqui a pouco?", ct);
                return;
            }

            RecordUsage(response.Usage);

            if (response.StopReason == "refusal")
            {
                _logger.LogInformation("Recusa do modelo: {Details}", response.StopDetails?.Category);
                Rollback(turnStart);
                await Say(sink, "Hmm, nisso eu não posso ajudar.", ct);
                return;
            }

            var assistant = new List<BetaContentBlockParam>();
            var toolResults = new List<BetaContentBlockParam>();
            var looseText = new List<string>();

            foreach (var block in response.Content)
            {
                if (block.TryPickText(out var text))
                {
                    assistant.Add(new BetaTextBlockParam { Text = text.Text });
                    if (!string.IsNullOrWhiteSpace(text.Text)) looseText.Add(text.Text.Trim());
                }
                else if (block.TryPickThinking(out var thinking))
                {
                    assistant.Add(new BetaThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
                }
                else if (block.TryPickRedactedThinking(out var redacted))
                {
                    assistant.Add(new BetaRedactedThinkingBlockParam { Data = redacted.Data });
                }
                else if (block.TryPickFallback(out var fallback))
                {
                    assistant.Add(new BetaFallbackBlockParam
                    {
                        From = new BetaFallbackInfoParam { Model = fallback.From.Model },
                        To = new BetaFallbackInfoParam { Model = fallback.To.Model },
                        Trigger = JsonSerializer.SerializeToElement(fallback.Trigger),
                    });
                }
                else if (block.TryPickToolUse(out var toolUse))
                {
                    assistant.Add(new BetaToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
                    var outcome = await _executor.ExecuteAsync(toolUse.Name, toolUse.Input, sink, ct);
                    if (toolUse.Name == "falar" && !outcome.IsError) spoke = true;
                    toolResults.Add(new BetaToolResultBlockParam
                    {
                        ToolUseID = toolUse.ID,
                        Content = outcome.Text,
                        IsError = outcome.IsError,
                    });
                }
            }

            _history.Add(new BetaAssistantMessageParam { Content = assistant });

            if (toolResults.Count == 0)
            {
                // O modelo encerrou. Se ele respondeu em texto solto em vez de
                // usar falar, ainda assim o usuário ouve a resposta.
                if (!spoke && looseText.Count > 0)
                    await Say(sink, string.Join(" ", looseText), ct);
                return;
            }

            _history.Add(new BetaUserMessageParam { Content = toolResults });

            if (!_spend.CanSpend())
            {
                await Say(sink, "Acabou minha energia de pensar por hoje.", ct);
                return;
            }
        }

        _logger.LogWarning("Turno encerrado por MaxToolRounds ({Max})", _options.MaxToolRounds);
    }

    private MessageCreateParams BuildParams() => new()
    {
        Model = _options.Model,
        MaxTokens = 4096,
        Betas = [FallbackBeta],
        Fallbacks = new Default(),
        OutputConfig = new BetaOutputConfig { Effort = ParseEffort(_options.Effort) },
        System = new List<BetaTextBlockParam>
        {
            new() { Text = SystemPrompt.Text, CacheControl = new BetaCacheControlEphemeral() },
        },
        Tools = _catalog.All.Select(ToApiTool).ToList(),
        Messages = [.. _history],
    };

    private static BetaToolUnion ToApiTool(ToolDefinition tool)
    {
        // Schema inteiro (type, properties, required, additionalProperties=false),
        // já sem os limites que o strict não aceita.
        var schema = ApiSchema.Strip(tool.Schema)
            .ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value));
        return new BetaTool
        {
            Name = tool.Name,
            Description = tool.Description,
            Strict = true,
            InputSchema = InputSchema.FromRawUnchecked(schema),
        };
    }

    private static Effort ParseEffort(string effort) => effort.ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => Effort.Low,
    };

    private void RecordUsage(BetaUsage usage)
    {
        var cost = _spend.Record(
            usage.InputTokens,
            usage.OutputTokens,
            usage.CacheReadInputTokens ?? 0,
            usage.CacheCreationInputTokens ?? 0);
        _logger.LogInformation("Turno: {In} in / {Out} out / cache {Read} lido — US$ {Cost:F4} (hoje US$ {Today:F3} de {Budget})",
            usage.InputTokens, usage.OutputTokens, usage.CacheReadInputTokens ?? 0, cost, _spend.SpentToday, _spend.DailyBudget);
    }

    private void Rollback(int count)
    {
        if (_history.Count > count) _history.RemoveRange(count, _history.Count - count);
    }

    private Task<ToolOutcome> Say(IActionSink sink, string text, CancellationToken ct) =>
        _executor.ExecuteAsync("falar",
            new Dictionary<string, JsonElement> { ["texto"] = JsonSerializer.SerializeToElement(text) }, sink, ct);
}

/// <summary>
/// O modo strict da API não aceita limites numéricos nem de tamanho no
/// schema; eles saem daqui e continuam valendo no nosso validador (SchemaCheck).
/// </summary>
public static class ApiSchema
{
    private static readonly string[] Unsupported = ["maxLength", "minLength", "minimum", "maximum"];

    public static JsonObject Strip(JsonObject schema)
    {
        var copy = schema.DeepClone().AsObject();
        foreach (var (_, prop) in copy["properties"]!.AsObject())
        {
            if (prop is not JsonObject p) continue;
            var hints = new List<string>();
            if (p["maxLength"] is JsonNode max) hints.Add($"máximo {max} caracteres");
            if (p["minimum"] is JsonNode min && p["maximum"] is JsonNode maxN) hints.Add($"entre {min} e {maxN}");
            foreach (var key in Unsupported) p.Remove(key);
            if (hints.Count > 0)
                p["description"] = $"{p["description"]?.GetValue<string>()} ({string.Join(", ", hints)})".Trim();
        }
        return copy;
    }
}

public sealed class ClaudeBrainFactory(
    AnthropicClient client, ToolCatalog catalog, ToolExecutor executor, SpendGuard spend,
    PimpolhoOptions options, ILoggerFactory loggers) : IBrainFactory
{
    public string Name => "claude";

    public IBrain Create() => new ClaudeBrain(client, catalog, executor, spend, options, loggers.CreateLogger<ClaudeBrain>());
}
