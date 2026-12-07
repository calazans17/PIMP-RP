using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Email;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>E-mail pelo conector do Gmail do Claude: lê na conversa, envia só com confirmação.</summary>
public class EmailTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class FakeSender : IEmailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];

        public Task<string> SendAsync(string to, string subject, string body, CancellationToken ct)
        {
            Sent.Add((to, subject, body));
            return Task.FromResult("ENVIADO");
        }
    }

    private sealed class FakeClaude(params JsonObject[] replies) : IClaudeProcessFactory
    {
        private readonly Queue<JsonObject> _replies = new(replies);
        public List<string> Args { get; } = [];
        public IReadOnlyDictionary<string, string>? Env { get; private set; }

        public IClaudeProcess Start(string command, IReadOnlyList<string> args, string workDir,
            IReadOnlyDictionary<string, string>? env = null)
        {
            Args.AddRange(args);
            Env = env;
            return new Proc(this);
        }

        private sealed class Proc(FakeClaude owner) : IClaudeProcess
        {
            public bool IsAlive => true;

            public Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct) =>
                Task.FromResult(new JsonObject
                {
                    ["type"] = "result", ["is_error"] = false, ["session_id"] = "s1",
                    ["structured_output"] = owner._replies.Dequeue(),
                });

            public void Dispose() { }
        }
    }

    private sealed class ScriptedRunner(string stdout) : ICommandRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public List<string?> Stdin { get; } = [];

        public Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
            string? stdin, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add(args);
            Stdin.Add(stdin);
            return Task.FromResult(new CommandResult(0, stdout, ""));
        }
    }

    private static JsonObject Reply(string fala) =>
        new() { ["fala"] = fala, ["emocao"] = "nenhuma", ["acao"] = "nenhuma", ["lugar"] = "nenhum" };

    private (SubscriptionMind Mind, FakeSender Sender) Create(FakeClaude fake, PimpolhoOptions options)
    {
        var sender = new FakeSender();
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "p")), null, null, sender);
        var mind = new SubscriptionMind(fake, new ToolExecutor(catalog), options,
            new MemoryStore(Path.Combine(_dir.Path, "m.json")), [], NullLogger.Instance, email: true);
        return (mind, sender);
    }

    private static string Arg(List<string> args, string flag) => args[args.IndexOf(flag) + 1];

    [Fact]
    public async Task Conversa_le_o_gmail_mas_nunca_tem_a_ferramenta_de_envio()
    {
        var fake = new FakeClaude(Reply("Tem dois e-mails novos."));
        var options = new PimpolhoOptions { DataDir = _dir.Path, Email = true };
        var (mind, _) = Create(fake, options);
        using var _ = mind;

        await new SubscriptionBrain(mind).HandleAsync(new BrainTurn("tem email novo?", null), new RecordingSink(), default);

        var allowed = Arg(fake.Args, "--allowedTools");
        Assert.Contains("WebSearch", allowed);
        Assert.Contains("mcp__claude_ai_Gmail__search_threads", allowed);
        Assert.DoesNotContain("send_message", allowed);
        Assert.Equal("mcp__claude_ai_Gmail__send_message", Arg(fake.Args, "--disallowedTools"));
        Assert.Contains("Gmail", Arg(fake.Args, "--system-prompt"));
        Assert.Equal("0", fake.Env!["MAX_THINKING_TOKENS"]);  // conversa rápida: sem pensamento estendido
    }

    [Fact]
    public async Task Enviar_email_so_sai_com_confirmacao()
    {
        JsonObject Send()
        {
            var r = Reply("Escrevi. Confirma aí?");
            r["enviar_email"] = new JsonObject
            {
                ["para"] = "ana@empresa.com", ["assunto"] = "Confirmado", ["corpo"] = "Oi Ana, confirmado. Pedro",
            };
            return r;
        }
        var (mind, sender) = Create(new FakeClaude(Send(), Send()), new PimpolhoOptions { DataDir = _dir.Path, Email = true });
        using var _ = mind;

        var refused = new RecordingSink(approve: false);
        await new SubscriptionBrain(mind).HandleAsync(new BrainTurn("responde a Ana", null), refused, default);
        Assert.Empty(sender.Sent);
        Assert.Contains(refused.Confirmations, c => c.Summary.Contains("ana@empresa.com") && c.Summary.Contains("Oi Ana"));

        await new SubscriptionBrain(mind).HandleAsync(new BrainTurn("pode mandar", null), new RecordingSink(), default);
        Assert.Equal([("ana@empresa.com", "Confirmado", "Oi Ana, confirmado. Pedro")], sender.Sent);
    }

    [Fact]
    public async Task Envio_confirmado_roda_um_claude_que_so_tem_a_ferramenta_de_envio()
    {
        var runner = new ScriptedRunner("""{"type":"result","is_error":false,"result":"ENVIADO"}""");
        var sender = new ClaudeEmailSender(new PimpolhoOptions { DataDir = _dir.Path }, runner);

        await sender.SendAsync("ana@empresa.com", "Oi", "Tudo certo.", default);

        var args = runner.Calls.Single().ToList();
        Assert.Equal("mcp__claude_ai_Gmail__send_message", Arg(args, "--allowedTools"));
        Assert.Equal("", Arg(args, "--tools"));
        Assert.Contains("<para>ana@empresa.com</para>", runner.Stdin.Single());

        var failing = new ClaudeEmailSender(new PimpolhoOptions { DataDir = _dir.Path },
            new ScriptedRunner("""{"type":"result","is_error":false,"result":"ERRO: ferramenta não existe"}"""));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SendAsync("a@b.com", "x", "y", default));
        Assert.Contains("ferramenta não existe", error.Message);
    }

    [Fact]
    public async Task Ferramenta_recusa_endereco_invalido()
    {
        var sender = new FakeSender();
        var executor = new ToolExecutor(ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "p")), null, null, sender));
        var outcome = await executor.ExecuteAsync("enviar_email", new Dictionary<string, JsonElement>
        {
            ["para"] = JsonSerializer.SerializeToElement("isso não é email"),
            ["assunto"] = JsonSerializer.SerializeToElement("a"),
            ["corpo"] = JsonSerializer.SerializeToElement("b"),
        }, new RecordingSink(), default);
        Assert.Contains("inválido", outcome.Text);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public void Sem_email_nada_de_email_no_schema_nem_no_prompt()
    {
        Assert.Null(SubscriptionMind.BuildSchema([])["properties"]!["enviar_email"]);
        Assert.NotNull(SubscriptionMind.BuildSchema([], email: true)["properties"]!["enviar_email"]);
        Assert.DoesNotContain("Gmail", SubscriptionPrompt.Build("", false));
    }
}
