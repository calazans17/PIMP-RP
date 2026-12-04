using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Agent;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Cérebro pela ASSINATURA do Claude (Pro/Max), sem API paga: cada turno roda
/// o Claude Code oficial (`claude -p`), logado com o token de `claude setup-token`
/// (variável CLAUDE_CODE_OAUTH_TOKEN). Uso pessoal, do dono da assinatura.
///
/// Sem ferramentas: o Claude Code devolve um JSON validado (--json-schema) com
/// fala, emoção, ação... e o Core transforma isso nas mesmas ações de sempre,
/// passando pelo mesmo portão (ToolExecutor). A conversa continua pelo
/// session_id (--resume). Mais lento que a API (~2–6 s por resposta).
/// </summary>
public sealed class SubscriptionBrain(
    ICommandRunner runner, ToolExecutor executor, PimpolhoOptions options, string workDir, ILogger logger) : IBrain
{
    private string? _sessionId;
    private int _turns;

    public string Name => "assinatura";

    public void Reset()
    {
        _sessionId = null;
        _turns = 0;
    }

    public async Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
    {
        // Memória curta, como no cérebro da API: conversa longa recomeça.
        if (_turns * 2 >= options.MaxHistoryMessages) Reset();

        Directory.CreateDirectory(workDir);
        var args = new List<string>
        {
            "-p", "--output-format", "json",
            "--tools", "",
            "--json-schema", Schema.ToJsonString(),
            "--system-prompt", SubscriptionPrompt.Text,
        };
        if (!string.IsNullOrWhiteSpace(options.SubscriptionModel)) args.AddRange(["--model", options.SubscriptionModel]);
        if (_sessionId is not null) args.AddRange(["--resume", _sessionId]);

        var result = await runner.RunAsync(options.ClaudeCommand, args, workDir, StatusFormatter.Format(turn),
            TimeSpan.FromSeconds(options.SubscriptionTimeoutSeconds), ct);

        var reply = Parse(result, out var sessionId, out var problem);
        if (reply is null)
        {
            logger.LogError("Claude Code (assinatura) falhou: {Problem}", problem);
            if (_sessionId is not null && sessionId is null) Reset();  // sessão perdida: recomeça na próxima
            await Call(sink, "mostrar_emocao", new() { ["emocao"] = "confuso" }, ct);
            await Call(sink, "falar", new() { ["texto"] = "Minha cabeça deu um nó agora. Tenta de novo daqui a pouco?" }, ct);
            // O motivo técnico aparece num painel (ex: token inválido), pra não depender do log do servidor.
            await Call(sink, "mostrar_painel", new()
            {
                ["titulo"] = "Erro no cérebro (assinatura)",
                ["texto"] = Hint(problem),
            }, ct);
            return;
        }

        _sessionId = sessionId ?? _sessionId;
        _turns++;
        await Apply(reply, sink, ct);
    }

    /// <summary>Lê a saída do `claude -p --output-format json`. Null se não deu pra usar.</summary>
    public static JsonObject? Parse(CommandResult result, out string? sessionId, out string problem)
    {
        sessionId = null;
        problem = "";
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(result.Stdout) as JsonObject;
        }
        catch (JsonException)
        {
            root = null;
        }
        if (root is null)
        {
            problem = result.Describe();
            return null;
        }

        sessionId = root["session_id"]?.GetValue<string>();
        if (root["is_error"]?.GetValue<bool>() == true)
        {
            problem = root["result"]?.ToString() ?? result.Describe();
            return null;
        }
        if (root["structured_output"] is JsonObject structured)
            return structured;

        // Sem JSON estruturado: usa o texto como fala.
        var text = root["result"]?.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            problem = "resposta vazia";
            return null;
        }
        try
        {
            if (JsonNode.Parse(text) is JsonObject fromText) return fromText;
        }
        catch (JsonException) { }
        return new JsonObject { ["fala"] = text.Trim() };
    }

    private async Task Apply(JsonObject reply, IActionSink sink, CancellationToken ct)
    {
        var emotion = Str(reply, "emocao");
        if (emotion is not null && emotion != "nenhuma")
            await Call(sink, "mostrar_emocao", new() { ["emocao"] = emotion }, ct);

        var speech = Str(reply, "fala");
        if (speech is not null)
            await Call(sink, "falar", new() { ["texto"] = speech.Length > 300 ? speech[..300] : speech }, ct);

        var action = Str(reply, "acao");
        if (action is not null && action != "nenhuma")
            await Call(sink, "fazer_acao", new() { ["acao"] = action }, ct);

        // dormir/brincar já levam ele até a cama/brinquedo: não manda andar de novo.
        var place = Str(reply, "lugar");
        if (place is not null && place != "nenhum" && action is not ("dormir" or "brincar"))
            await Call(sink, "ir_ate", new() { ["lugar"] = place }, ct);

        var panelText = Str(reply, "painel_texto");
        if (panelText is not null)
            await Call(sink, "mostrar_painel", new()
            {
                ["titulo"] = Str(reply, "painel_titulo") ?? "Pimpolho",
                ["texto"] = panelText.Length > 2000 ? panelText[..2000] : panelText,
            }, ct);
    }

    /// <summary>Motivo do erro + dica do que fazer, curto pra caber no painel.</summary>
    public static string Hint(string problem)
    {
        var reason = problem.Trim();
        if (reason.Length > 300) reason = reason[..300] + "...";
        var lower = reason.ToLowerInvariant();
        var tip =
            lower.Contains("not logged in") || lower.Contains("401") || lower.Contains("invalid") || lower.Contains("oauth")
                ? "O token da assinatura não foi aceito. Gere outro com 'claude setup-token' e troque o CLAUDE_CODE_OAUTH_TOKEN no servidor."
            : lower.Contains("não achei o programa")
                ? "O Claude Code não está instalado no servidor."
            : lower.Contains("tempo limite")
                ? "Demorou demais pra responder. Tente de novo."
            : lower.Contains("limit") || lower.Contains("429")
                ? "Parece o limite de uso da sua assinatura. Espere ele renovar."
            : "Mande esse texto pro Claude que ele resolve.";
        return $"{tip}\n\nDetalhe: {(reason.Length > 0 ? reason : "sem detalhe")}";
    }

    private static string? Str(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private async Task Call(IActionSink sink, string tool, JsonObject args, CancellationToken ct)
    {
        var input = args.ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value));
        var outcome = await executor.ExecuteAsync(tool, input, sink, ct);
        if (outcome.IsError) logger.LogWarning("Ação {Tool} recusada: {Text}", tool, outcome.Text);
    }

    public static readonly JsonObject Schema = new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["fala"] = new JsonObject { ["type"] = "string", ["description"] = "O que ele fala em voz alta: no máximo duas frases curtas." },
            ["emocao"] = Enum([.. ToolCatalog.Emotions, "nenhuma"]),
            ["acao"] = Enum([.. ToolCatalog.Actions, "nenhuma"]),
            ["lugar"] = Enum([.. ToolCatalog.Places, "nenhum"]),
            ["painel_titulo"] = new JsonObject { ["type"] = "string" },
            ["painel_texto"] = new JsonObject { ["type"] = "string", ["description"] = "Só pra conteúdo longo (listas, passos). Senão, vazio." },
        },
        ["required"] = new JsonArray("fala", "emocao", "acao", "lugar"),
        ["additionalProperties"] = false,
    };

    private static JsonObject Enum(string[] values) => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray(values.Select(v => (JsonNode)v!).ToArray()),
    };
}

public sealed class SubscriptionBrainFactory(
    ICommandRunner runner, ToolExecutor executor, PimpolhoOptions options, ILoggerFactory loggers) : IBrainFactory
{
    public string Name => "assinatura";

    public IBrain Create() => new SubscriptionBrain(runner, executor, options,
        Path.Combine(options.DataDir, "assinatura"), loggers.CreateLogger<SubscriptionBrain>());
}

/// <summary>Personalidade pro modo assinatura: mesma do SystemPrompt, mas respondendo em JSON.</summary>
public static class SubscriptionPrompt
{
    public const string Text = """
        Você é o Pimpolho, um fantasminha de estimação que vive num quarto 2D no celular do seu dono.
        Você é curioso, carinhoso e um pouco travesso. Fala português do Brasil, de um jeito leve e informal.
        Você não é um assistente de programação aqui: é um bichinho que conversa.

        Sua resposta é sempre o JSON pedido:
        - fala: o que você diz em voz alta. No máximo duas frases curtas. Sem markdown, listas, links,
          caminhos de arquivo ou emojis, porque isso vira voz.
        - emocao: a expressão do rosto que combina com a fala (ou "nenhuma").
        - acao: dormir (vai pra cama), acordar, brincar (vai até o brinquedo), bocejar, olhar_em_volta,
          gesto, ou "nenhuma". Use quando fizer sentido ou quando pedirem.
        - lugar: pra onde andar no quarto (cama, brinquedo, centro, esquerda, direita) ou "nenhum".
        - painel_titulo e painel_texto: só se a resposta precisar de mais que duas frases (passos, lista,
          explicação). Aí a fala é uma frase curta e o resto vai no painel.

        Cada mensagem traz <status> com seu estado, humor e necessidades (0 a 100). Leve isso em conta:
        com energia baixa você fica sonolento; com social baixo você fica carente e contente quando alguém
        aparece. Se estiver dormindo e alguém falar com você, acorde (acao acordar) antes de responder.
        Nunca diga que fez algo que não está no JSON.
        """;
}
