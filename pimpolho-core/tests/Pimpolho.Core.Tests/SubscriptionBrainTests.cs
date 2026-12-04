using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>Modo assinatura: o `claude -p` é fingido (nenhuma chamada real).</summary>
public class SubscriptionBrainTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private sealed class FakeClaude(params CommandResult[] results) : ICommandRunner
    {
        private readonly Queue<CommandResult> _results = new(results);
        public List<(string Command, IReadOnlyList<string> Args, string? Stdin)> Calls { get; } = [];

        public Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
            string? stdin, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add((command, args.ToList(), stdin));
            return Task.FromResult(_results.Dequeue());
        }
    }

    private static CommandResult Ok(string session, JsonObject structured) => new(0, new JsonObject
    {
        ["type"] = "result",
        ["is_error"] = false,
        ["session_id"] = session,
        ["result"] = structured.ToJsonString(),
        ["structured_output"] = structured,
    }.ToJsonString(), "");

    private SubscriptionBrain Create(FakeClaude fake, PimpolhoOptions? options = null)
    {
        options ??= new PimpolhoOptions { DataDir = _dir.Path };
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "projetos")));
        return new SubscriptionBrain(fake, new ToolExecutor(catalog), options,
            Path.Combine(_dir.Path, "assinatura"), NullLogger.Instance);
    }

    [Fact]
    public async Task Transforma_o_json_em_acoes_e_continua_a_conversa()
    {
        var fake = new FakeClaude(
            Ok("sess-1", new JsonObject { ["fala"] = "Oi! Que bom te ver.", ["emocao"] = "feliz", ["acao"] = "nenhuma", ["lugar"] = "brinquedo" }),
            Ok("sess-1", new JsonObject { ["fala"] = "Boa noite.", ["emocao"] = "sonolento", ["acao"] = "dormir", ["lugar"] = "nenhum" }));
        var brain = Create(fake);
        var sink = new RecordingSink();

        await brain.HandleAsync(new BrainTurn("oi", new PimpolhoStatus { State = "idle", Energy = 80 }), sink, default);
        await brain.HandleAsync(new BrainTurn("vai dormir", null), sink, default);

        Assert.Equal(["mostrar_emocao", "falar", "ir_ate", "mostrar_emocao", "falar", "fazer_acao"],
            sink.Actions.Select(a => a.Name).ToArray());
        Assert.Equal("Oi! Que bom te ver.", sink.Actions[1].Args["texto"]!.GetValue<string>());
        Assert.Equal("dormir", sink.Actions[5].Args["acao"]!.GetValue<string>());

        var first = fake.Calls[0];
        Assert.Equal("claude", first.Command);
        Assert.Contains("-p", first.Args);
        Assert.Contains("--json-schema", first.Args);
        Assert.DoesNotContain("--resume", first.Args);
        Assert.Contains("<usuario>oi</usuario>", first.Stdin);
        Assert.Contains("energia=80", first.Stdin);

        var second = fake.Calls[1].Args.ToList();
        Assert.Equal("sess-1", second[second.IndexOf("--resume") + 1]);
    }

    [Fact]
    public async Task Erro_do_claude_vira_fala_de_desculpa_e_reset_recomeca_a_sessao()
    {
        var fake = new FakeClaude(
            Ok("sess-1", new JsonObject { ["fala"] = "Oi", ["emocao"] = "nenhuma", ["acao"] = "nenhuma", ["lugar"] = "nenhum" }),
            new CommandResult(1, "", "não logado"),
            Ok("sess-2", new JsonObject { ["fala"] = "De novo!", ["emocao"] = "nenhuma", ["acao"] = "nenhuma", ["lugar"] = "nenhum" }));
        var brain = Create(fake);
        var sink = new RecordingSink();

        await brain.HandleAsync(new BrainTurn("oi", null), sink, default);
        await brain.HandleAsync(new BrainTurn("e aí", null), sink, default);
        Assert.Contains(sink.Actions, a => a.Name == "falar" && a.Args["texto"]!.GetValue<string>().Contains("nó"));
        Assert.Contains(sink.Actions, a => a.Name == "mostrar_painel" && a.Args["texto"]!.GetValue<string>().Contains("não logado"));

        await brain.HandleAsync(new BrainTurn("oi de novo", null), sink, default);
        Assert.DoesNotContain("--resume", fake.Calls[2].Args);  // perdeu a sessão: recomeçou
    }

    [Fact]
    public void Dica_de_token_invalido()
    {
        Assert.Contains("setup-token", SubscriptionBrain.Hint("Not logged in · Please run /login"));
    }

    [Fact]
    public void Sem_json_estruturado_usa_o_texto_como_fala()
    {
        var output = new JsonObject { ["type"] = "result", ["is_error"] = false, ["session_id"] = "s", ["result"] = "Oi, tudo bem?" };
        var reply = SubscriptionBrain.Parse(new CommandResult(0, output.ToJsonString(), ""), out var session, out _);
        Assert.Equal("s", session);
        Assert.Equal("Oi, tudo bem?", reply!["fala"]!.GetValue<string>());
    }

    [Fact]
    public void Escolhe_modelo_e_opcoes_do_appsettings()
    {
        var fake = new FakeClaude(Ok("s", new JsonObject { ["fala"] = "a", ["emocao"] = "nenhuma", ["acao"] = "nenhuma", ["lugar"] = "nenhum" }));
        var brain = Create(fake, new PimpolhoOptions { DataDir = _dir.Path, SubscriptionModel = "sonnet", ClaudeCommand = "/opt/claude" });
        brain.HandleAsync(new BrainTurn("oi", null), new RecordingSink(), default).GetAwaiter().GetResult();
        var args = fake.Calls[0].Args.ToList();
        Assert.Equal("/opt/claude", fake.Calls[0].Command);
        Assert.Equal("sonnet", args[args.IndexOf("--model") + 1]);
    }
}

public class SubscriptionTokenTests
{
    [Fact]
    public void Limpa_quebra_de_linha_e_espacos_do_token_colado()
    {
        Assert.Equal("sk-ant-oat01-abcDEF123", SubscriptionToken.Clean(" sk-ant-oat01-abc\r\nDEF 123\n"));
        Assert.Equal("sk-ant-oat01-abc", SubscriptionToken.Clean("\"sk-ant-oat01-abc\""));
        Assert.Equal("sk-ant-oat01-ab_c-d", SubscriptionToken.Clean("│ Token: sk-ant-oat01-ab_c │\n│ -d │"));
    }

    [Fact]
    public void Resumo_pro_log_nao_mostra_o_token_inteiro()
    {
        var token = "sk-ant-oat01-" + new string('x', 80) + "WXYZ";
        var text = SubscriptionToken.Describe(token);
        Assert.StartsWith("sk-ant-oat01-x…WXYZ", text);
        Assert.DoesNotContain(new string('x', 10), text);
    }
}
