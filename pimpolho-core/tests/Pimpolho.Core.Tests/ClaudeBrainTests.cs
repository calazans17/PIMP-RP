using System.Text.Json.Nodes;
using Anthropic;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Safety;
using Pimpolho.Core.Tasks;
using static Pimpolho.Core.Tests.ScriptedApi;

namespace Pimpolho.Core.Tests;

/// <summary>Testa o laço do cérebro Claude contra uma API fake (nenhuma chamada real, nenhum gasto).</summary>
public class ClaudeBrainTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private (ClaudeBrain brain, SpendGuard spend) Create(ScriptedApi api, decimal budget = 1m)
    {
        var client = new AnthropicClient
        {
            ApiKey = "sk-ant-teste",
            BaseUrl = "https://api.fake.local",
            HttpClient = new HttpClient(api),
            MaxRetries = 0,
        };
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "projetos")));
        var spend = new SpendGuard(Path.Combine(_dir.Path, "gasto.json"), budget);
        var options = new PimpolhoOptions();
        return (new ClaudeBrain(client, catalog, new ToolExecutor(catalog), spend, options, NullLogger.Instance), spend);
    }

    private static readonly BrainTurn Hello = new("oi pimpolho", new PimpolhoStatus
    {
        State = "idle", Mood = "feliz", Energy = 72.4, Curiosity = 30, Social = 55,
    });

    [Fact]
    public async Task Ferramentas_viram_acoes_e_o_turno_fecha()
    {
        var api = new ScriptedApi(
            Message("tool_use",
                Thinking("sig-1"),
                ToolUse("t1", "mostrar_emocao", new JsonObject { ["emocao"] = "feliz" }),
                ToolUse("t2", "falar", new JsonObject { ["texto"] = "Oi! Que bom te ver." })),
            Message("end_turn"));
        var (brain, spend) = Create(api);
        var sink = new RecordingSink();

        await brain.HandleAsync(Hello, sink, default);

        Assert.Equal(["mostrar_emocao", "falar"], sink.Actions.Select(a => a.Name));
        Assert.Equal(2, api.Requests.Count);
        Assert.True(spend.SpentToday > 0);
    }

    [Fact]
    public async Task Requisicao_leva_status_ferramentas_strict_fallback_e_cache()
    {
        var api = new ScriptedApi(Message("end_turn", Text("oi")));
        var (brain, _) = Create(api);

        await brain.HandleAsync(Hello, new RecordingSink(), default);

        var (request, body) = api.Requests[0];
        Assert.Equal("claude-opus-5-5", body["model"]!.GetValue<string>());
        Assert.Equal("default", body["fallbacks"]!.GetValue<string>());
        Assert.Contains("server-side-fallback-2026-07-01", string.Join(",", request.Headers.GetValues("anthropic-beta")));
        Assert.Equal("low", body["output_config"]!["effort"]!.GetValue<string>());
        Assert.NotNull(body["system"]![0]!["cache_control"]);

        var tools = body["tools"]!.AsArray();
        Assert.Equal(7, tools.Count);
        Assert.All(tools, t => Assert.True(t!["strict"]!.GetValue<bool>()));
        Assert.DoesNotContain("maxLength", tools.ToJsonString());

        var userText = body["messages"]![0]!["content"]!.ToJsonString();
        Assert.Contains("estado=idle", userText);
        Assert.Contains("energia=72", userText);
        Assert.Contains("oi pimpolho", userText);
    }

    [Fact]
    public async Task Segunda_requisicao_devolve_thinking_intacto_e_resultados()
    {
        var api = new ScriptedApi(
            Message("tool_use", Thinking("assinatura-original"),
                ToolUse("t1", "mostrar_emocao", new JsonObject { ["emocao"] = "pirado" })),
            Message("end_turn"));
        var (brain, _) = Create(api);

        await brain.HandleAsync(Hello, new RecordingSink(), default);

        var messages = api.Requests[1].Body["messages"]!.AsArray();
        Assert.Equal(3, messages.Count);
        var assistant = messages[1]!["content"]!.AsArray();
        Assert.Equal("thinking", assistant[0]!["type"]!.GetValue<string>());
        Assert.Equal("assinatura-original", assistant[0]!["signature"]!.GetValue<string>());
        var result = messages[2]!["content"]![0]!;
        Assert.Equal("tool_result", result["type"]!.GetValue<string>());
        Assert.Equal("t1", result["tool_use_id"]!.GetValue<string>());
        Assert.True(result["is_error"]!.GetValue<bool>()); // "pirado" não é emoção válida
    }

    [Fact]
    public async Task Texto_solto_ainda_vira_fala()
    {
        var api = new ScriptedApi(Message("end_turn", Text("Oi, tudo bem?")));
        var (brain, _) = Create(api);
        var sink = new RecordingSink();

        await brain.HandleAsync(Hello, sink, default);

        var (name, args) = Assert.Single(sink.Actions);
        Assert.Equal("falar", name);
        Assert.Equal("Oi, tudo bem?", args["texto"]!.GetValue<string>());
    }

    [Fact]
    public async Task Recusa_desfaz_o_turno_no_historico()
    {
        var api = new ScriptedApi(
            Message("refusal"),
            Message("end_turn", Text("oi de novo")));
        var (brain, _) = Create(api);
        var sink = new RecordingSink();

        await brain.HandleAsync(Hello, sink, default);
        Assert.Equal("falar", Assert.Single(sink.Actions).Name);

        await brain.HandleAsync(Hello, new RecordingSink(), default);
        // O turno recusado não ficou na conversa: a segunda chamada só tem a mensagem nova.
        Assert.Single(api.Requests[1].Body["messages"]!.AsArray());
    }

    [Fact]
    public async Task Sem_orcamento_nem_chama_a_api()
    {
        var api = new ScriptedApi();
        var (brain, spend) = Create(api, budget: 0.000001m);
        spend.Record(1000, 0, 0, 0);
        var sink = new RecordingSink();

        await brain.HandleAsync(Hello, sink, default);

        Assert.Empty(api.Requests);
        Assert.Equal("falar", Assert.Single(sink.Actions).Name);
    }

    [Fact]
    public async Task Para_no_limite_de_rodadas()
    {
        var loop = Enumerable.Range(0, 10)
            .Select(i => Message("tool_use", ToolUse($"t{i}", "fazer_acao", new JsonObject { ["acao"] = "gesto" })))
            .ToArray();
        var api = new ScriptedApi(loop);
        var (brain, _) = Create(api);

        await brain.HandleAsync(Hello, new RecordingSink(), default);

        Assert.Equal(new PimpolhoOptions().MaxToolRounds, api.Requests.Count);
    }
}
