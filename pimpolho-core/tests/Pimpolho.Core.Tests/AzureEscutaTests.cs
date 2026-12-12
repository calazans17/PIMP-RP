using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Tests;

public class AzureEscutaTests
{
    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpRequestMessage? Last { get; private set; }
        public byte[] LastBody { get; private set; } = [];
        public string? LastContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Last = request;
            LastBody = await request.Content!.ReadAsByteArrayAsync(ct);
            LastContentType = request.Content.Headers.GetValues("Content-Type").Single();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeWhisper(string text) : ISpeechToText
    {
        public int Calls { get; private set; }
        public float[]? Last { get; private set; }
        public string Status => "pronto";
        public bool Ready => true;
        public Task<string> TranscribeAsync(float[] samples, CancellationToken ct) { Calls++; Last = samples; return Task.FromResult(text); }
    }

    private static AzureSpeechToText Azure(Handler handler, string key = "chave-azure", Func<DateTime>? clock = null) =>
        new(new SpeechOptions { AzureKey = key }, new HttpClient(handler), NullLogger<AzureSpeechToText>.Instance, clock);

    private static FallbackSpeechToText Ouvido(ISpeechToText azure, ISpeechToText whisper) =>
        new(azure, whisper, NullLogger<FallbackSpeechToText>.Instance);

    private static readonly float[] Fala = [0.1f, -0.2f, 0.3f, -0.1f];

    [Fact]
    public async Task Azure_ouve_em_portugues_com_a_chave_no_cabecalho()
    {
        var handler = new Handler(HttpStatusCode.OK, """{"RecognitionStatus":"Success","DisplayText":"Pimpolho, que horas são?"}""");
        var texto = await Azure(handler).TranscribeAsync(Fala, CancellationToken.None);

        Assert.Equal("Pimpolho, que horas são?", texto);
        var url = handler.Last!.RequestUri!.ToString();
        Assert.StartsWith("https://brazilsouth.stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1", url);
        Assert.Contains("language=pt-BR", url);
        Assert.DoesNotContain("chave", url);  // a chave nunca vai na URL
        Assert.Equal("chave-azure", handler.Last.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
        Assert.Contains("samplerate=16000", handler.LastContentType);
        Assert.True(Wav.IsWav(handler.LastBody));
        Assert.Equal(44 + Fala.Length * 2, handler.LastBody.Length);
    }

    [Fact]
    public async Task Azure_sem_fala_no_audio_devolve_vazio()
    {
        var handler = new Handler(HttpStatusCode.OK, """{"RecognitionStatus":"NoMatch"}""");
        Assert.Equal("", await Azure(handler).TranscribeAsync(Fala, CancellationToken.None));
    }

    [Fact]
    public void Azure_sem_chave_fica_desligada_e_o_whisper_ouve()
    {
        var azure = Azure(new Handler(HttpStatusCode.OK, "{}"), key: "");
        Assert.False(azure.Ready);
        var ouvido = Ouvido(azure, new FakeWhisper("oi"));
        Assert.True(ouvido.Ready);
        Assert.Equal("pronto", ouvido.Status);
    }

    [Fact]
    public async Task Azure_falhou_o_whisper_ouve_a_mesma_frase()
    {
        var whisper = new FakeWhisper("Pimpolho, oi");
        var ouvido = Ouvido(Azure(new Handler(HttpStatusCode.InternalServerError, "{}")), whisper);

        Assert.Equal("Pimpolho, oi", await ouvido.TranscribeAsync(Fala, CancellationToken.None));
        Assert.Equal(1, whisper.Calls);
    }

    [Fact]
    public async Task Cota_do_mes_acabou_da_um_tempo_e_depois_tenta_de_novo()
    {
        var agora = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var handler = new Handler(HttpStatusCode.TooManyRequests, "{}");
        var azure = Azure(handler, clock: () => agora);
        var whisper = new FakeWhisper("oi");
        var ouvido = Ouvido(azure, whisper);

        await ouvido.TranscribeAsync(Fala, CancellationToken.None);
        await ouvido.TranscribeAsync(Fala, CancellationToken.None);
        Assert.Equal(1, handler.Calls);  // a 2ª frase nem bate na Azure: vai direto no Whisper
        Assert.Equal(2, whisper.Calls);
        Assert.True(azure.Paused);

        agora += AzureSpeechToText.Pause + TimeSpan.FromSeconds(1);
        await ouvido.TranscribeAsync(Fala, CancellationToken.None);
        Assert.Equal(2, handler.Calls);  // passou o tempo: tenta a Azure de novo
    }

    [Fact]
    public async Task Voz_de_longe_chega_mais_alta_pro_ouvido()
    {
        var whisper = new FakeWhisper("oi");
        var ouvido = Ouvido(Azure(new Handler(HttpStatusCode.OK, "{}"), key: ""), whisper);

        await ouvido.TranscribeAsync([0.05f, -0.1f, 0.02f], CancellationToken.None);
        Assert.Equal(0.8, Math.Abs(whisper.Last![1]), 3);  // 8x no máximo, pra não virar chiado
    }

    [Fact]
    public void Volume_que_ja_esta_bom_ou_silencio_nao_mexe()
    {
        float[] alto = [0.95f, -0.5f];
        Assert.Same(alto, AudioConvert.Normalize(alto));
        float[] silencio = [0.0001f, -0.0002f];
        Assert.Same(silencio, AudioConvert.Normalize(silencio));
        Assert.Equal(0.9, AudioConvert.Normalize([0.3f, -0.1f])[0], 3);
    }
}
