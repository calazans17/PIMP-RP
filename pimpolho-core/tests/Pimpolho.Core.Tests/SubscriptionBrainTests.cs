using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>Modo assinatura: o Claude Code é fingido (nenhuma chamada real).</summary>
public class SubscriptionBrainTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Claude Code de mentira: cada processo responde os results da fila, em ordem.</summary>
    private sealed class FakeClaude(params JsonObject[] results) : IClaudeProcessFactory
    {
        private readonly Queue<JsonObject> _results = new(results);
        public List<List<string>> Starts { get; } = [];
        public List<string> Messages { get; } = [];
        public bool KillAfterNext { get; set; }
        /// <summary>Pedaços do JSON da resposta, entregues antes do result (como o --include-partial-messages).</summary>
        public Queue<string[]> Partials { get; } = new();
        /// <summary>Ações que o app já tinha recebido quando o result chegou.</summary>
        public RecordingSink? Sink { get; set; }
        public List<int> ActionsBeforeResult { get; } = [];

        public IClaudeProcess Start(string command, IReadOnlyList<string> args, string workDir,
            IReadOnlyDictionary<string, string>? env = null)
        {
            Starts.Add([command, .. args]);
            return new Proc(this);
        }

        private sealed class Proc(FakeClaude owner) : IClaudeProcess
        {
            public bool IsAlive { get; private set; } = true;

            public Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct)
            {
                owner.Messages.Add(text);
                if (owner.KillAfterNext) { IsAlive = false; owner.KillAfterNext = false; }
                return Task.FromResult(owner._results.Dequeue());
            }

            public Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct, Action<string> onAnswer)
            {
                if (owner.Partials.TryDequeue(out var parts))
                    foreach (var part in parts) onAnswer(part);
                owner.ActionsBeforeResult.Add(owner.Sink?.Actions.Count ?? 0);
                return SendAsync(text, timeout, ct);
            }

            public void Dispose() => IsAlive = false;
        }
    }

    private static JsonObject Ok(string session, JsonObject structured) => new()
    {
        ["type"] = "result",
        ["is_error"] = false,
        ["session_id"] = session,
        ["result"] = structured.ToJsonString(),
        ["structured_output"] = structured,
    };

    private static JsonObject Err(string text) => new() { ["type"] = "result", ["is_error"] = true, ["result"] = text };

    private static JsonObject Reply(string fala, string emocao = "nenhuma", string acao = "nenhuma", string lugar = "nenhum") =>
        new() { ["fala"] = fala, ["emocao"] = emocao, ["acao"] = acao, ["lugar"] = lugar };

    private (SubscriptionMind mind, IBrainFactory factory) Create(FakeClaude fake, PimpolhoOptions? options = null,
        IReadOnlyList<string>? repos = null)
    {
        options ??= new PimpolhoOptions { DataDir = _dir.Path };
        repos ??= [];
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "projetos")), repos.ToList());
        var mind = new SubscriptionMind(fake, new ToolExecutor(catalog), options,
            new MemoryStore(Path.Combine(_dir.Path, "memoria.json")), repos, NullLogger.Instance);
        return (mind, new SubscriptionBrainFactory(mind));
    }

    [Fact]
    public async Task Depois_de_reiniciar_retoma_a_conversa_recente()
    {
        // Antes de reiniciar: uma troca guardada (no disco ou vinda da cópia do app).
        new MemoryStore(Path.Combine(_dir.Path, "memoria.json")).RecordExchange("meu cachorro se chama Thor", "Que nome forte!");

        var fake = new FakeClaude(Ok("sess-9", Reply("Lembro sim!")), Ok("sess-9", Reply("Beleza.")));
        var (mind, factory) = Create(fake);
        using var _ = mind;
        var brain = factory.Create();
        await brain.HandleAsync(new BrainTurn("lembra do meu cachorro?", null), new RecordingSink(), default);
        await brain.HandleAsync(new BrainTurn("e aí", null), new RecordingSink(), default);

        Assert.Contains("<conversa_recente>", fake.Messages[0]);
        Assert.Contains("Thor", fake.Messages[0]);
        Assert.DoesNotContain("<conversa_recente>", fake.Messages[1]);  // mesma conversa: não repete
    }

    [Fact]
    public async Task Pedido_de_alarme_vira_acao_pro_celular()
    {
        var reply = Reply("Fechado, te acordo às sete!", "feliz");
        reply["alarme"] = new JsonObject
        {
            ["tipo"] = "alarme", ["segundos"] = 0, ["horario"] = "07:00", ["data"] = "", ["texto"] = "Hora de acordar!",
        };
        var fake = new FakeClaude(Ok("s", reply));
        var (mind, factory) = Create(fake);
        using var _ = mind;
        var sink = new RecordingSink();

        await factory.Create().HandleAsync(new BrainTurn("me acorda às 7",
            new PimpolhoStatus { Alarmes = "timer: miojo às 14:32" }), sink, default);

        var alarm = Assert.Single(sink.Actions, a => a.Name == "alarme").Args;
        Assert.Equal("alarme", alarm["tipo"]!.GetValue<string>());
        Assert.Equal("07:00", alarm["horario"]!.GetValue<string>());
        Assert.Equal("Hora de acordar!", alarm["texto"]!.GetValue<string>());
        Assert.Contains("<alarmes>timer: miojo às 14:32</alarmes>", fake.Messages[0]);
    }

    [Fact]
    public async Task Senha_dita_nao_chega_no_modelo_nem_na_memoria()
    {
        var reply = Reply("Não guardo segredo! Melhor trocar essa senha.");
        reply["lembrar"] = "A senha do banco é hunter22";
        var fake = new FakeClaude(Ok("s", reply));
        var (mind, factory) = Create(fake);
        using var _ = mind;

        await factory.Create().HandleAsync(new BrainTurn("anota aí: minha senha é hunter22", null), new RecordingSink(), default);

        Assert.DoesNotContain("hunter22", fake.Messages[0]);
        Assert.Contains(Secrets.Mark, fake.Messages[0]);
        var memory = new MemoryStore(Path.Combine(_dir.Path, "memoria.json"));
        Assert.DoesNotContain(memory.Facts, f => f.Contains("hunter22"));
        Assert.DoesNotContain(memory.Recent, e => e.Voce.Contains("hunter22"));
    }

    private static string Arg(List<string> args, string flag) => args[args.IndexOf(flag) + 1];

    [Fact]
    public async Task Um_claude_aberto_pra_varias_mensagens_e_json_vira_acoes()
    {
        var fake = new FakeClaude(
            Ok("sess-1", Reply("Oi! Que bom te ver.", "feliz", lugar: "brinquedo")),
            Ok("sess-1", Reply("Boa noite.", "sonolento", "dormir", "cama")));
        var (mind, factory) = Create(fake);
        using var _ = mind;
        var brain = factory.Create();
        var sink = new RecordingSink();

        await brain.HandleAsync(new BrainTurn("oi", new PimpolhoStatus { State = "idle", Energy = 80 }), sink, default);
        await brain.HandleAsync(new BrainTurn("vai dormir", null), sink, default);

        Assert.Single(fake.Starts);  // o mesmo processo respondeu as duas
        Assert.Equal(["mostrar_emocao", "falar", "ir_ate", "backup", "mostrar_emocao", "falar", "fazer_acao", "backup"],
            sink.Actions.Select(a => a.Name).ToArray());  // dormir já vai pra cama: sem ir_ate; backup no fim de cada turno
        Assert.Contains("<usuario>oi</usuario>", fake.Messages[0]);
        Assert.Contains("energia=80", fake.Messages[0]);
        Assert.Contains("<agora>", fake.Messages[0]);

        var args = fake.Starts[0];
        Assert.Equal("claude", args[0]);
        Assert.Equal("stream-json", Arg(args, "--input-format"));
        Assert.Equal("sonnet", Arg(args, "--model"));
        Assert.Equal("WebSearch,WebFetch", Arg(args, "--tools"));
        Assert.Equal("WebSearch,WebFetch", Arg(args, "--allowedTools"));
        Assert.DoesNotContain("--resume", args);
    }

    [Fact]
    public async Task Conversa_continua_em_outra_conexao_e_depois_que_o_processo_morre()
    {
        var fake = new FakeClaude(Ok("sess-1", Reply("Oi")), Ok("sess-1", Reply("De novo")), Ok("sess-1", Reply("E aí")),
            Ok("sess-1", Reply("Voltei")));
        var (mind, factory) = Create(fake);
        using var _ = mind;

        await factory.Create().HandleAsync(new BrainTurn("oi", null), new RecordingSink(), default);
        await factory.Create().HandleAsync(new BrainTurn("oi de novo", null), new RecordingSink(), default);
        Assert.Single(fake.Starts);  // celular reconectou: mesma cabeça, mesmo processo

        fake.KillAfterNext = true;
        await factory.Create().HandleAsync(new BrainTurn("tchau", null), new RecordingSink(), default);
        await factory.Create().HandleAsync(new BrainTurn("voltei", null), new RecordingSink(), default);

        Assert.Equal(2, fake.Starts.Count);  // processo morreu: abriu outro...
        Assert.Equal("sess-1", Arg(fake.Starts[1], "--resume"));  // ...continuando a mesma conversa
    }

    [Fact]
    public async Task Sessao_salva_em_disco_volta_com_resume_e_se_falhar_recomeca()
    {
        Directory.CreateDirectory(Path.Combine(_dir.Path, "assinatura"));
        File.WriteAllText(Path.Combine(_dir.Path, "assinatura", "sessao.txt"), "velha");
        var fake = new FakeClaude(Err("No conversation found with session ID: velha"), Ok("nova", Reply("Oi!")));
        var (mind, factory) = Create(fake);
        using var _ = mind;
        var sink = new RecordingSink();

        await factory.Create().HandleAsync(new BrainTurn("oi", null), sink, default);

        Assert.Equal(2, fake.Starts.Count);
        Assert.Equal("velha", Arg(fake.Starts[0], "--resume"));
        Assert.DoesNotContain("--resume", fake.Starts[1]);
        Assert.Contains(sink.Actions, a => a.Name == "falar" && a.Args["texto"]!.GetValue<string>() == "Oi!");
        Assert.Equal("nova", File.ReadAllText(Path.Combine(_dir.Path, "assinatura", "sessao.txt")));
    }

    [Fact]
    public async Task Erro_de_token_nao_tenta_de_novo_e_mostra_painel_com_dica()
    {
        var fake = new FakeClaude(Err("Failed to authenticate. API Error: 401 Invalid bearer token"));
        var (mind, factory) = Create(fake);
        using var _ = mind;
        var sink = new RecordingSink();

        await factory.Create().HandleAsync(new BrainTurn("oi", null), sink, default);

        Assert.Single(fake.Starts);
        Assert.Contains(sink.Actions, a => a.Name == "falar" && a.Args["texto"]!.GetValue<string>().Contains("nó"));
        Assert.Contains(sink.Actions, a => a.Name == "mostrar_painel" && a.Args["texto"]!.GetValue<string>().Contains("setup-token"));
    }

    [Fact]
    public async Task Lembra_fatos_e_coloca_no_prompt_da_proxima_vez()
    {
        var reply = Reply("Prazer, Pedro!");
        reply["lembrar"] = "Se chama Pedro";
        var fake = new FakeClaude(Ok("s", reply));
        var (mind, factory) = Create(fake);
        using (mind)
            await factory.Create().HandleAsync(new BrainTurn("meu nome é Pedro", null), new RecordingSink(), default);

        Assert.Equal(["Se chama Pedro"], new MemoryStore(Path.Combine(_dir.Path, "memoria.json")).Facts);

        var fake2 = new FakeClaude(Ok("s", Reply("Oi Pedro")));
        var (mind2, factory2) = Create(fake2);
        using (mind2)
            await factory2.Create().HandleAsync(new BrainTurn("oi", null), new RecordingSink(), default);
        Assert.Contains("- Se chama Pedro", Arg(fake2.Starts[0], "--system-prompt"));
    }

    [Fact]
    public async Task Pedido_de_projeto_passa_pela_confirmacao_e_entra_na_fila()
    {
        var reply = Reply("Bora, vou pedir pro agente.", "focado");
        reply["pedido_projeto"] = new JsonObject
        {
            ["titulo"] = "Chapéu no Pimpolho",
            ["descricao"] = "Desenhar um chapéu de festa nele",
            ["repositorio"] = "pimpolho",
        };
        var fake = new FakeClaude(Ok("s", reply), Ok("s", Reply("Tá na fila!")));
        var (mind, factory) = Create(fake, repos: ["pimpolho"]);
        using var _ = mind;
        var sink = new RecordingSink(approve: true);

        await factory.Create().HandleAsync(new BrainTurn("coloca um chapéu em você", null), sink, default);

        Assert.Single(sink.Confirmations);
        var queued = await new ProjectQueue(Path.Combine(_dir.Path, "projetos")).ListAsync(default);
        Assert.Single(queued);
        Assert.Equal("pimpolho", queued[0].Repo);
        Assert.Contains("repositorio", Arg(fake.Starts[0], "--json-schema"));
        Assert.Contains("pedido_projeto", Arg(fake.Starts[0], "--system-prompt"));

        // Na mensagem seguinte ele vê o andamento do pedido.
        await factory.Create().HandleAsync(new BrainTurn("e aí?", null), new RecordingSink(), default);
        Assert.Contains("<projetos>", fake.Messages[1]);
        Assert.Contains("Chapéu no Pimpolho", fake.Messages[1]);
    }

    [Fact]
    public void Sem_json_estruturado_usa_o_texto_como_fala()
    {
        var output = new JsonObject { ["type"] = "result", ["is_error"] = false, ["session_id"] = "s", ["result"] = "Oi, tudo bem?" };
        var reply = SubscriptionMind.Parse(output, out var session, out _);
        Assert.Equal("s", session);
        Assert.Equal("Oi, tudo bem?", reply!["fala"]!.GetValue<string>());
    }

    [Fact]
    public void Dica_de_token_invalido()
    {
        Assert.Contains("setup-token", SubscriptionMind.Hint("Not logged in · Please run /login"));
    }

    [Fact]
    public async Task Fala_sai_assim_que_o_texto_dela_fecha_sem_esperar_o_resto()
    {
        var fake = new FakeClaude(Ok("s", Reply("Oi! \"Tudo\" bem?", "feliz")));
        // A fala é o primeiro campo; as aspas escapadas não podem cortar o texto no meio.
        fake.Partials.Enqueue(["{\"fala\": \"Oi! \\\"Tu", "do\\\" bem?\"", ", \"emocao\": \"fel"]);
        var sink = new RecordingSink();
        fake.Sink = sink;
        var (mind, factory) = Create(fake);
        using var _ = mind;

        await factory.Create().HandleAsync(new BrainTurn("oi", null), sink, default);

        Assert.Equal(1, fake.ActionsBeforeResult[0]);  // falou antes do result chegar
        Assert.Equal("falar", sink.Actions[0].Name);
        Assert.Equal("Oi! \"Tudo\" bem?", Assert.Single(sink.Actions, a => a.Name == "falar").Args["texto"]!.GetValue<string>());
        Assert.Contains(sink.Actions, a => a.Name == "mostrar_emocao");
    }

    [Fact]
    public async Task Sem_pedacos_a_fala_sai_no_fim_como_antes()
    {
        var fake = new FakeClaude(Ok("s", Reply("Beleza.", "feliz")));
        fake.Partials.Enqueue(["{\"fala\": \"Bele"]);  // não fechou: espera o result
        var sink = new RecordingSink();
        fake.Sink = sink;
        var (mind, factory) = Create(fake);
        using var _ = mind;

        await factory.Create().HandleAsync(new BrainTurn("oi", null), sink, default);

        Assert.Equal(0, fake.ActionsBeforeResult[0]);
        Assert.Equal("Beleza.", Assert.Single(sink.Actions, a => a.Name == "falar").Args["texto"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("{\"fala\": \"Oi", null)]
    [InlineData("{\"fala\": \"Oi!\"", "Oi!")]
    [InlineData("{\"fala\":\"linha\\nnova\", \"x\"", "linha\nnova")]
    [InlineData("{\"fala\": \"barra \\\\\"", "barra \\")]
    [InlineData("{\"emocao\": \"feliz\"", null)]
    [InlineData("{\"fala\"", null)]
    public void Acha_a_fala_no_json_pela_metade(string json, string? fala)
    {
        Assert.Equal(fala, EarlySpeech.FindFala(json));
    }

    [Fact]
    public void Pede_a_resposta_em_pedacos()
    {
        var (mind, _) = Create(new FakeClaude());
        using var _m = mind;
        Assert.Contains("--include-partial-messages", mind.BuildArgs(null));
    }

    [Fact]
    public void Sem_ferramentas_quando_configurado_vazio()
    {
        var (mind, _) = Create(new FakeClaude(), new PimpolhoOptions { DataDir = _dir.Path, SubscriptionTools = "", SubscriptionModel = "" });
        using var _m = mind;
        var args = mind.BuildArgs(null);
        Assert.Equal("", Arg(args, "--tools"));
        Assert.DoesNotContain("--allowedTools", args);
        Assert.DoesNotContain("--model", args);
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

/// <summary>O processo de verdade, com um script de shell fazendo papel do Claude Code.</summary>
public class ClaudeProcessTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Script(string body)
    {
        var path = Path.Combine(_dir.Path, "fake-claude.sh");
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public async Task Responde_cada_mensagem_com_o_result_dela_e_ignora_o_resto()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = Script("""
            n=0
            while read line; do
              n=$((n+1))
              echo '{"type":"system","subtype":"init"}'
              echo 'linha qualquer'
              echo "{\"type\":\"result\",\"is_error\":false,\"session_id\":\"s\",\"result\":\"resposta $n\"}"
            done
            """);
        using var process = new ClaudeProcess(script, [], _dir.Path, NullLogger.Instance);

        var first = await process.SendAsync("oi", TimeSpan.FromSeconds(10), default);
        var second = await process.SendAsync("de novo", TimeSpan.FromSeconds(10), default);

        Assert.Equal("resposta 1", first["result"]!.GetValue<string>());
        Assert.Equal("resposta 2", second["result"]!.GetValue<string>());
        Assert.True(process.IsAlive);
    }

    [Fact]
    public async Task Entrega_so_os_pedacos_do_bloco_da_resposta()
    {
        if (OperatingSystem.IsWindows()) return;
        // Imita o --include-partial-messages: um bloco de texto, o bloco StructuredOutput
        // em pedaços e o result no fim.
        var script = Script("""
            read line
            echo '{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text"}}}'
            echo '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"pensando"}}}'
            echo '{"type":"stream_event","event":{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","name":"StructuredOutput"}}}'
            echo '{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\\"fala\\": \\"Oi"}}}'
            echo '{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"!\\"}"}}}'
            echo '{"type":"result","is_error":false,"session_id":"s","result":"ok"}'
            read line
            """);
        using var process = new ClaudeProcess(script, [], _dir.Path, NullLogger.Instance);
        var parts = new List<string>();

        var result = await process.SendAsync("oi", TimeSpan.FromSeconds(10), default, parts.Add);

        Assert.Equal(["{\"fala\": \"Oi", "!\"}"], parts);
        Assert.Equal("ok", result["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task Se_o_programa_fecha_devolve_erro_com_o_stderr()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = Script("read line; echo 'token ruim' >&2; exit 1\n");
        using var process = new ClaudeProcess(script, [], _dir.Path, NullLogger.Instance);

        var result = await process.SendAsync("oi", TimeSpan.FromSeconds(10), default);

        Assert.True(result["is_error"]!.GetValue<bool>());
        Assert.Contains("fechou", result["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task Passou_do_tempo_mata_o_processo()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = Script("read line; sleep 30\n");
        using var process = new ClaudeProcess(script, [], _dir.Path, NullLogger.Instance);

        var result = await process.SendAsync("oi", TimeSpan.FromMilliseconds(500), default);

        Assert.True(result["is_error"]!.GetValue<bool>());
        Assert.Contains("tempo limite", result["result"]!.GetValue<string>());
        await Task.Delay(300);
        Assert.False(process.IsAlive);
    }
}
