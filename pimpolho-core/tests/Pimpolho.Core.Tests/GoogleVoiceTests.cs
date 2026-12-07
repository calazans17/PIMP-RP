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
