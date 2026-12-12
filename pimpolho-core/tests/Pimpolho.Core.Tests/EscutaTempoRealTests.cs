using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Tests;

/// <summary>Escuta em tempo real (audio_stream) pelo WebSocket, com reconhecedores falsos.</summary>
public class EscutaTempoRealTests : IClassFixture<EscutaTempoRealTests.Factory>
{
    public sealed class FakeStreaming : IStreamingSpeechToText
    {
        public bool Ready { get; set; } = true;
        /// <summary>O texto "entendido" depois de cada pedaço.</summary>
        public string[] Partials { get; set; } = [];
        public string Final { get; set; } = "";
        public bool FailOnFinish { get; set; }
        public int BytesPushed { get; private set; }

        public IStreamingRecognition Start(Action<string> onPartial) => new Recognition(this, onPartial);

        private sealed class Recognition(FakeStreaming owner, Action<string> onPartial) : IStreamingRecognition
        {
            private int _pushes;

            public void Push(byte[] pcm16k)
            {
                owner.BytesPushed += pcm16k.Length;
                if (_pushes < owner.Partials.Length) onPartial(owner.Partials[_pushes]);
                _pushes++;
            }

            public Task<string> FinishAsync(CancellationToken ct) => owner.FailOnFinish
                ? throw new InvalidOperationException("caiu")
                : Task.FromResult(owner.Final);

            public void Dispose() { }
        }
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();
        public VoiceWebSocketTests.FakeStt Stt { get; } = new();
        public FakeStreaming Streaming { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Speech:Enabled", "false");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ISpeechToText>(Stt);
                services.AddSingleton<IStreamingSpeechToText>(Streaming);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    private readonly Factory _factory;

    public EscutaTempoRealTests(Factory factory) => _factory = factory;

    private static async Task<JsonObject> Receive(WebSocket ws)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[65536];
        var result = await ws.ReceiveAsync(buffer, cts.Token);
        return JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count))!.AsObject();
    }

    private async Task<(WebSocket ws, JsonObject welcome)> Connect()
    {
        var ws = await _factory.Server.CreateWebSocketClient().ConnectAsync(new Uri("ws://localhost/ws"), default);
        var welcome = await Receive(ws);
        await Send(ws, new JsonObject { ["type"] = "hello" });
        return (ws, welcome);
    }

    private static Task Send(WebSocket ws, JsonObject msg) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, default);

    private static Task Stream(WebSocket ws, string id, string fase, double seconds = 0, string? escuta = null)
    {
        var msg = new JsonObject { ["type"] = "audio_stream", ["id"] = id, ["fase"] = fase };
        if (seconds > 0) msg["audio"] = Convert.ToBase64String(new byte[(int)(seconds * 16000) * 2]);
        if (escuta is not null) msg["escuta"] = escuta;
        if (fase == "fim") msg["status"] = new JsonObject { ["state"] = "listening" };
        return Send(ws, msg);
    }

    private static async Task<List<JsonObject>> UntilDone(WebSocket ws)
    {
        var all = new List<JsonObject>();
        while (true)
        {
            var m = await Receive(ws);
            all.Add(m);
            if (m["type"]!.GetValue<string>() == "done") return all;
        }
    }

    private static string Type(JsonObject m) => m["type"]!.GetValue<string>();

    [Fact]
    public async Task Welcome_avisa_que_aceita_audio_em_pedacos()
    {
        var (ws, welcome) = await Connect();
        using var _ = ws;
        Assert.Contains("audio_stream", welcome["recursos"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    [Fact]
    public async Task Texto_sai_enquanto_fala_e_o_final_vira_resposta()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Streaming.Ready = true;
        _factory.Streaming.FailOnFinish = false;
        _factory.Streaming.Partials = ["Pimpolho", "Pimpolho que horas"];
        _factory.Streaming.Final = "Pimpolho, que horas são?";

        await Stream(ws, "s1", "inicio", escuta: "palavra");
        await Stream(ws, "s1", "pedaco", 0.5);
        Assert.Equal("Pimpolho", (await Receive(ws))["text"]!.GetValue<string>());
        await Stream(ws, "s1", "pedaco", 0.5);
        var parcial = await Receive(ws);
        Assert.Equal("transcript_parcial", Type(parcial));
        Assert.Equal("s1", parcial["reply_to"]!.GetValue<string>());
        Assert.Equal("Pimpolho que horas", parcial["text"]!.GetValue<string>());

        await Stream(ws, "s1", "fim");
        var msgs = await UntilDone(ws);
        var transcript = msgs.First(m => Type(m) == "transcript");
        Assert.Equal("Pimpolho, que horas são?", transcript["text"]!.GetValue<string>());
        Assert.Null(transcript["ignorado"]);
        Assert.Contains(msgs, m => Type(m) == "action");
    }

    [Fact]
    public async Task Sem_o_nome_no_modo_ouvinte_e_ignorado()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Streaming.Ready = true;
        _factory.Streaming.FailOnFinish = false;
        _factory.Streaming.Partials = [];
        _factory.Streaming.Final = "vou ali na padaria";

        await Stream(ws, "s2", "inicio", escuta: "palavra");
        await Stream(ws, "s2", "pedaco", 1.0);
        await Stream(ws, "s2", "fim");
        var msgs = await UntilDone(ws);
        Assert.True(msgs.Single(m => Type(m) == "transcript")["ignorado"]!.GetValue<bool>());
        Assert.DoesNotContain(msgs, m => Type(m) == "action");
    }

    [Fact]
    public async Task Tempo_real_caiu_transcreve_o_audio_inteiro_no_fim()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Streaming.Ready = true;
        _factory.Streaming.Partials = [];
        _factory.Streaming.FailOnFinish = true;
        _factory.Stt.Next = "oi pimpolho";

        await Stream(ws, "s3", "inicio");
        await Stream(ws, "s3", "pedaco", 0.5);
        await Stream(ws, "s3", "pedaco", 0.5);
        await Stream(ws, "s3", "fim");
        var msgs = await UntilDone(ws);
        Assert.Equal("oi pimpolho", msgs.First(m => Type(m) == "transcript")["text"]!.GetValue<string>());
        Assert.Equal(16000, _factory.Stt.SamplesSeen);  // os dois pedaços juntos: 1 s
        _factory.Streaming.FailOnFinish = false;
    }

    [Fact]
    public async Task Sem_azure_junta_os_pedacos_e_transcreve_no_fim()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Streaming.Ready = false;
        _factory.Stt.Next = "pimpolho, tudo bem?";

        await Stream(ws, "s4", "inicio");
        await Stream(ws, "s4", "pedaco", 1.5);
        await Stream(ws, "s4", "fim");
        var msgs = await UntilDone(ws);
        Assert.Equal("pimpolho, tudo bem?", msgs.First(m => Type(m) == "transcript")["text"]!.GetValue<string>());
        Assert.Equal(24000, _factory.Stt.SamplesSeen);
        _factory.Streaming.Ready = true;
    }

    [Fact]
    public async Task Cancelar_descarta_sem_responder()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Streaming.Partials = [];
        await Stream(ws, "s5", "inicio");
        await Stream(ws, "s5", "pedaco", 0.2);
        await Stream(ws, "s5", "cancelar");
        await Stream(ws, "s5", "fim");  // já foi descartado: nada acontece

        // Prova que nada saiu: a próxima coisa que chega é a resposta de uma mensagem nova.
        await Send(ws, new JsonObject { ["type"] = "user_message", ["id"] = "u1", ["text"] = "oi",
            ["status"] = new JsonObject { ["state"] = "idle" } });
        var first = await Receive(ws);
        Assert.Equal("u1", first["reply_to"]?.GetValue<string>());
    }
}
