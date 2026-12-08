using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Tests;

/// <summary>Voz do Google (Chirp 3 HD) com o Piper de reserva.</summary>
public class GoogleVoiceTests
{
    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeTts(byte[]? wav, bool ready = true) : ITextToSpeech
    {
        public int Calls { get; private set; }
        public bool Ready => ready;
        public Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct) { Calls++; return Task.FromResult(wav); }
    }

    private static GoogleTextToSpeech Google(FakeHandler handler, string key = "chave-de-teste") =>
        new(new SpeechOptions { GoogleKey = key }, new HttpClient(handler), NullLogger<GoogleTextToSpeech>.Instance);

    [Fact]
    public async Task Pede_a_voz_em_portugues_e_devolve_wav()
    {
        var pcm = new byte[] { 1, 0, 2, 0 };
        var handler = new FakeHandler(HttpStatusCode.OK, $$"""{"audioContent":"{{Convert.ToBase64String(pcm)}}"}""");

        var wav = await Google(handler).SynthesizeAsync("Oi!\nTudo bem?", CancellationToken.None);

        Assert.NotNull(wav);
        Assert.True(Wav.IsWav(wav));
        Assert.Equal(48, wav.Length);
        var body = JsonNode.Parse(handler.LastBody!)!;
        Assert.Equal("Oi! Tudo bem?", body["input"]!["text"]!.GetValue<string>());
        Assert.Equal("pt-BR", body["voice"]!["languageCode"]!.GetValue<string>());
        // A chave vai no cabeçalho, nunca na URL.
        Assert.DoesNotContain("chave", handler.Last!.RequestUri!.ToString());
        Assert.Equal("chave-de-teste", handler.Last.Headers.GetValues("X-Goog-Api-Key").Single());
    }

    [Fact]
    public async Task Sem_chave_fica_desligada()
    {
        var google = Google(new FakeHandler(HttpStatusCode.OK, "{}"), key: "");
        Assert.False(google.Ready);
        Assert.Null(await google.SynthesizeAsync("oi", CancellationToken.None));
    }

    [Fact]
    public async Task Google_falhou_usa_o_piper()
    {
        var google = Google(new FakeHandler(HttpStatusCode.TooManyRequests, """{"error":"cota"}"""));
        var piper = new FakeTts(Wav.FromPcm16([1, 0], 22050));
        var voz = new FallbackTextToSpeech(google, piper);

        var wav = await voz.SynthesizeAsync("oi", CancellationToken.None);

        Assert.NotNull(wav);
        Assert.Equal(1, piper.Calls);
        Assert.Equal("google", voz.Name);
    }

    [Fact]
    public async Task Google_funcionando_nem_chama_o_piper()
    {
        var google = new FakeTts(Wav.FromPcm16([1, 0], 24000));
        var piper = new FakeTts(Wav.FromPcm16([1, 0], 22050));
        await new FallbackTextToSpeech(google, piper).SynthesizeAsync("oi", CancellationToken.None);
        Assert.Equal(0, piper.Calls);
    }

    [Fact]
    public void Tom_do_pimpolho_so_muda_a_taxa_do_wav()
    {
        var wav = Wav.FromPcm16([1, 0, 2, 0], 22050);
        var faster = Wav.Retime(wav, 1.1);
        Assert.Equal(24255, BitConverter.ToInt32(faster, 24));       // taxa
        Assert.Equal(24255 * 2, BitConverter.ToInt32(faster, 28));   // bytes por segundo
        Assert.Equal(wav[44..], faster[44..]);                       // o som em si não muda
        Assert.Equal(22050, BitConverter.ToInt32(wav, 24));          // o original fica intacto
    }
}

/// <summary>Voz fofinha local (Kokoro): mesmo protocolo do Piper, outro programa e outros argumentos.</summary>
public class KokoroVoiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private sealed class CapturingRunner : Pimpolho.Core.Agent.ICommandRunner
    {
        public string? Command { get; private set; }
        public IReadOnlyList<string> Args { get; private set; } = [];

        public Task<Pimpolho.Core.Agent.CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
            string? stdin, TimeSpan timeout, CancellationToken ct)
        {
            Command = command;
            Args = args;
            var output = args[args.ToList().IndexOf("--output_file") + 1];
            File.WriteAllBytes(output, Wav.FromPcm16(new byte[400], 24000));
            return Task.FromResult(new Pimpolho.Core.Agent.CommandResult(0, "", ""));
        }
    }

    private SpeechOptions Options()
    {
        string Touch(string name) { var p = Path.Combine(_dir.Path, name); File.WriteAllText(p, ""); return p; }
        return new SpeechOptions
        {
            Engine = "kokoro",
            KokoroCommand = Touch("python"),  // não é executável: o modo aberto falha e cai no simples
            KokoroScript = Touch("kokoro_servidor.py"),
            KokoroModel = Touch("kokoro.onnx"),
            KokoroVoices = Touch("voices.bin"),
        };
    }

    [Fact]
    public async Task Usa_o_kokoro_com_a_voz_e_o_tom_do_pimpolho()
    {
        var options = Options();
        var runner = new CapturingRunner();
        using var tts = new PiperTextToSpeech(options, runner, NullLogger<PiperTextToSpeech>.Instance);

        Assert.True(tts.Ready);
        Assert.Equal("kokoro", tts.Engine);
        var wav = await tts.SynthesizeAsync("Oi!", CancellationToken.None);

        Assert.Equal(options.KokoroCommand, runner.Command);
        Assert.Equal(options.KokoroScript, runner.Args[0]);
        Assert.Equal("pf_dora", runner.Args[runner.Args.ToList().IndexOf("--voice") + 1]);
        Assert.Equal("0.8", runner.Args[runner.Args.ToList().IndexOf("--speed") + 1]);
        Assert.Equal("0", runner.Args[runner.Args.ToList().IndexOf("--robo") + 1]);  // voz natural, sem metálico
        Assert.NotNull(wav);
        Assert.Equal((int)Math.Round(24000 * 1.22), BitConverter.ToInt32(wav, 24));  // tom: mais agudo, sem distorcer
    }

    [Fact]
    public void Sem_o_kokoro_instalado_fica_desligado()
    {
        var options = Options();
        options.KokoroModel = Path.Combine(_dir.Path, "nao-existe.onnx");
        using var tts = new PiperTextToSpeech(options, new CapturingRunner(), NullLogger<PiperTextToSpeech>.Instance);
        Assert.False(tts.Ready);
    }
}
