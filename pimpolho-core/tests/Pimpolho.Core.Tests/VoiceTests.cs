using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Tests;

public class AudioConvertTests
{
    private static byte[] Pcm(params short[] samples) => samples.SelectMany(BitConverter.GetBytes).ToArray();

    [Fact]
    public void Estereo_vira_mono_pela_media()
    {
        var output = AudioConvert.Pcm16ToWhisper(Pcm(16384, 0, -16384, -16384), 16000, 2);
        Assert.Equal([0.25f, -0.5f], output);
    }

    [Fact]
    public void Reamostra_44100_pra_16000()
    {
        var oneSecond = Pcm(Enumerable.Repeat((short)8192, 44100).ToArray());
        var output = AudioConvert.Pcm16ToWhisper(oneSecond, 44100, 1);
        Assert.Equal(16000, output.Length);
        Assert.All(output, v => Assert.InRange(v, 0.249f, 0.251f));
    }

    [Fact]
    public void Formato_maluco_e_recusado()
    {
        Assert.Throws<ArgumentException>(() => AudioConvert.Pcm16ToWhisper(Pcm(1, 2), 0, 1));
        Assert.Throws<ArgumentException>(() => AudioConvert.Pcm16ToWhisper(Pcm(1, 2), 16000, 6));
    }

    [Theory]
    [InlineData(" [Música] ", "")]
    [InlineData("Oi Pimpolho (risos) tudo bem?", "Oi Pimpolho tudo bem?")]
    public void Limpa_marcacoes_do_whisper(string raw, string expected) =>
        Assert.Equal(expected, WhisperSpeechToText.Clean(raw));
}

/// <summary>Voz ponta a ponta pelo WebSocket, com um "Whisper" falso.</summary>
public class VoiceWebSocketTests : IClassFixture<VoiceWebSocketTests.Factory>
{
    public sealed class FakeStt : ISpeechToText
    {
        public string Status => "pronto";
        public bool Ready => true;
        public string Next { get; set; } = "oi";
        public int SamplesSeen { get; private set; }

        public Task<string> TranscribeAsync(float[] samples, CancellationToken ct)
        {
            SamplesSeen = samples.Length;
            return Task.FromResult(Next);
        }
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();
        public FakeStt Stt { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Speech:Enabled", "false");
            builder.ConfigureTestServices(services => services.AddSingleton<ISpeechToText>(Stt));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    private readonly Factory _factory;

    public VoiceWebSocketTests(Factory factory) => _factory = factory;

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
        await ws.SendAsync(Encoding.UTF8.GetBytes("""{"type":"hello"}"""), WebSocketMessageType.Text, true, default);
        return (ws, welcome);
    }

    private static Task SendAudio(WebSocket ws, string id, double seconds, int rate = 16000)
    {
        var pcm = new byte[(int)(seconds * rate) * 2];
        var msg = new JsonObject
        {
            ["type"] = "audio_message", ["id"] = id, ["sample_rate"] = rate, ["channels"] = 1,
            ["audio"] = Convert.ToBase64String(pcm),
            ["status"] = new JsonObject { ["state"] = "listening" },
        };
        return ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, default);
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

    [Fact]
    public async Task Welcome_diz_que_a_voz_esta_pronta()
    {
        var (ws, welcome) = await Connect();
        using var _ = ws;
        Assert.Equal("pronto", welcome["stt"]!.GetValue<string>());
    }

    [Fact]
    public async Task Fala_vira_texto_e_resposta()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Stt.Next = "oi pimpolho";

        await SendAudio(ws, "a1", 2.0, rate: 44100);
        var msgs = await UntilDone(ws);

        var transcript = msgs.First();
        Assert.Equal("transcript", transcript["type"]!.GetValue<string>());
        Assert.Equal("oi pimpolho", transcript["text"]!.GetValue<string>());
        Assert.Contains(msgs, m => m["type"]!.GetValue<string>() == "action" && m["name"]!.GetValue<string>() == "falar");
        Assert.Equal(32000, _factory.Stt.SamplesSeen); // 2 s reamostrados pra 16 kHz
    }

    [Fact]
    public async Task Silencio_pede_pra_repetir_sem_chamar_o_cerebro()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        _factory.Stt.Next = "";

        await SendAudio(ws, "a2", 1.0);
        var msgs = await UntilDone(ws);

        var fala = Assert.Single(msgs, m => m["type"]!.GetValue<string>() == "action");
        Assert.Contains("Fala de novo", fala["args"]!["texto"]!.GetValue<string>());
    }

    [Fact]
    public async Task Audio_corrompido_da_erro_e_fecha_o_turno()
    {
        var (ws, _) = await Connect();
        using var __ = ws;
        await ws.SendAsync(Encoding.UTF8.GetBytes("""{"type":"audio_message","id":"a3","sample_rate":16000,"audio":"%%%"}"""),
            WebSocketMessageType.Text, true, default);
        var msgs = await UntilDone(ws);
        Assert.Equal("error", msgs[0]["type"]!.GetValue<string>());
    }
}

/// <summary>A fala é cortada pra voz começar logo.</summary>
public class VoiceChunksTests
{
    [Fact]
    public void Primeira_frase_sai_sozinha_e_o_resto_junto()
    {
        var chunks = VoiceChunks.Split("Oi! Tudo certo por aqui. Hoje tá sol.\nVamos brincar?");
        Assert.Equal(["Oi!", "Tudo certo por aqui. Hoje tá sol. Vamos brincar?"], chunks);
    }

    [Fact]
    public void Frases_normais_saem_uma_por_pedaco()
    {
        var chunks = VoiceChunks.Split("Oi! Hoje eu aprendi uma coisa nova sobre os planetas. Saturno tem anéis de gelo e poeira. Muito legal, né?");
        Assert.Equal(["Oi!", "Hoje eu aprendi uma coisa nova sobre os planetas.", "Saturno tem anéis de gelo e poeira. Muito legal, né?"], chunks);
    }

    [Fact]
    public void Pedaco_longo_nao_passa_do_limite()
    {
        var frase = new string('a', 100) + ".";
        var chunks = VoiceChunks.Split(string.Join(" ", Enumerable.Repeat(frase, 5)));
        Assert.Equal(5, chunks.Count);  // dois juntos passariam de 180
        Assert.All(chunks, c => Assert.True(c.Length <= 180));
    }

    [Fact]
    public void Texto_sem_pontuacao_vira_um_pedaco()
    {
        Assert.Equal(["fala sem ponto"], VoiceChunks.Split("fala sem ponto"));
        Assert.Empty(VoiceChunks.Split("   "));
    }
}
