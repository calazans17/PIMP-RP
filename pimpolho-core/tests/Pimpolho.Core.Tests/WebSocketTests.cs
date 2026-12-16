using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Pimpolho.Core.Tests;

/// <summary>Ponta a ponta: Core de verdade em memória, cérebro offline, conversa pelo WebSocket.</summary>
public class WebSocketTests : IClassFixture<WebSocketTests.Factory>, IDisposable
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:Token", "segredo");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Pimpolho:ConfirmTimeoutSeconds", "5");
            builder.UseSetting("Speech:Enabled", "false");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    private readonly Factory _factory;
    private readonly WebSocket _ws;

    public WebSocketTests(Factory factory)
    {
        _factory = factory;
        _ws = factory.Server.CreateWebSocketClient().ConnectAsync(new Uri("ws://localhost/ws"), default).Result;
    }

    public void Dispose() => _ws.Dispose();

    private Task Send(object message) => _ws.SendAsync(
        Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(message)), WebSocketMessageType.Text, true, default);

    private async Task<JsonObject> Receive()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[16384];
        var result = await _ws.ReceiveAsync(buffer, cts.Token);
        if (result.MessageType == WebSocketMessageType.Close)
            return new JsonObject { ["type"] = "__closed" };
        return JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count))!.AsObject();
    }

    private async Task<List<JsonObject>> ReceiveUntilDone()
    {
        var all = new List<JsonObject>();
        while (true)
        {
            var msg = await Receive();
            all.Add(msg);
            if (msg["type"]!.GetValue<string>() is "done" or "__closed") return all;
        }
    }

    [Fact]
    public async Task Health_responde()
    {
        var health = await _factory.CreateClient().GetStringAsync("/health");
        Assert.Contains("\"brain\":\"offline\"", health);
    }

    [Fact]
    public async Task Conversa_basica()
    {
        var welcome = await Receive();
        Assert.Equal("welcome", welcome["type"]!.GetValue<string>());
        Assert.Equal("offline", welcome["brain"]!.GetValue<string>());

        await Send(new { type = "hello", token = "segredo", client = "teste" });
        await Send(new { type = "user_message", id = "u1", text = "oi", status = new { state = "idle", energy = 80 } });

        var msgs = await ReceiveUntilDone();
        var actions = msgs.Where(m => m["type"]!.GetValue<string>() == "action").ToList();
        Assert.Contains(actions, a => a["name"]!.GetValue<string>() == "falar");
        Assert.All(msgs, m => Assert.Equal("u1", m["reply_to"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Comando_logs_mostra_o_log_do_servidor_num_painel()
    {
        _factory.Services.GetRequiredService<Pimpolho.Core.Diagnostico.LogRecente>().Add("Alexa abriu o Pimpolho");
        await Receive(); // welcome
        await Send(new { type = "hello", token = "segredo", client = "teste" });
        await Send(new { type = "user_message", id = "l1", text = "/logs alexa" });

        var msgs = await ReceiveUntilDone();
        var painel = msgs.Single(m => m["type"]!.GetValue<string>() == "action" && m["name"]!.GetValue<string>() == "mostrar_painel");
        Assert.Contains("Alexa abriu o Pimpolho", painel["args"]!["texto"]!.GetValue<string>());
        Assert.DoesNotContain(msgs, m => m["name"]?.GetValue<string>() == "falar");  // não passou pelo cérebro
    }

    [Fact]
    public async Task Sem_hello_nao_conversa()
    {
        await Receive(); // welcome
        await Send(new { type = "user_message", id = "u1", text = "oi" });
        var error = await Receive();
        Assert.Equal("error", error["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task Token_errado_derruba_a_conexao()
    {
        await Receive(); // welcome
        await Send(new { type = "hello", token = "chute" });
        Assert.Equal("error", (await Receive())["type"]!.GetValue<string>());
        Assert.Equal("__closed", (await Receive())["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task Projeto_pede_confirmacao_e_registra()
    {
        await Receive(); // welcome
        await Send(new { type = "hello", token = "segredo" });
        await Send(new { type = "user_message", id = "u2", text = "Pimpolho, desenvolve um projeto de lista de compras" });

        JsonObject confirm;
        do { confirm = await Receive(); } while (confirm["type"]!.GetValue<string>() != "confirm_request");
        Assert.Equal("u2", confirm["reply_to"]!.GetValue<string>());

        await Send(new { type = "confirm", request_id = confirm["request_id"]!.GetValue<string>(), approved = true });
        await ReceiveUntilDone();

        var dir = Path.Combine(_factory.Dir.Path, "projetos");
        Assert.Contains(Directory.GetFiles(dir, "*.json"), f => f.Contains("pimpolho-desenvolve-um-projeto"));
    }
}
