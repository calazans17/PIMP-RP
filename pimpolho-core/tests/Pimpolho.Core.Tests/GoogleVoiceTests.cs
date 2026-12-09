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

    private static AzureTextToSpeech Azure(FakeHandler handler, string key = "chave-azure") =>
        new(new SpeechOptions { AzureKey = key }, new HttpClient(handler), NullLogger<AzureTextToSpeech>.Instance);

    private sealed class WavHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        }
    }

    [Fact]
    public async Task Azure_pede_a_thalita_em_portugues_com_tom_e_devolve_wav()
    {
        var handler = new WavHandler(HttpStatusCode.OK, Wav.FromPcm16([1, 0, 2, 0], 24000));
        var azure = new AzureTextToSpeech(new SpeechOptions { AzureKey = "chave-azure", AzureVoice = "pt-BR-ThalitaMultilingualNeural" },
            new HttpClient(handler), NullLogger<AzureTextToSpeech>.Instance);

        var wav = await azure.SynthesizeAsync("Oi! Tudo <bem> & você?", CancellationToken.None);

        Assert.NotNull(wav);
        Assert.True(Wav.IsWav(wav));
        Assert.Equal("https://brazilsouth.tts.speech.microsoft.com/cognitiveservices/v1", handler.Last!.RequestUri!.ToString());
        // A chave vai no cabeçalho, nunca na URL.
        Assert.Equal("chave-azure", handler.Last.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
        Assert.Equal("riff-24khz-16bit-mono-pcm", handler.Last.Headers.GetValues("X-Microsoft-OutputFormat").Single());
        Assert.Contains("pt-BR-ThalitaMultilingualNeural", handler.LastBody);
        Assert.Contains("<lang xml:lang='pt-BR'>", handler.LastBody);  // multilíngue: força português
        Assert.Contains("pitch='+8%'", handler.LastBody);
        Assert.Contains("Oi! Tudo &lt;bem&gt; &amp; você?", handler.LastBody);  // texto escapado no SSML
    }

    /// <summary>Responde com o status da vez (o último se repete) e guarda os corpos pedidos.</summary>
    private sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            var status = statuses[Math.Min(Bodies.Count - 1, statuses.Length - 1)];
            var body = status == HttpStatusCode.OK ? Wav.FromPcm16([1, 0], 24000) : [];
            return new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        }
    }

    private static AzureTextToSpeech AzureHd(SequenceHandler handler) =>
        new(new SpeechOptions { AzureKey = "chave-azure", AzurePitch = "+25%", AzureVoice = "pt-BR-Thalita:DragonHDLatestNeural",
                AzureVoiceReserva = "pt-BR-ThalitaMultilingualNeural" }, new HttpClient(handler),
            NullLogger<AzureTextToSpeech>.Instance);

    [Fact]
    public async Task Azure_thalita_hd_vai_sem_mexer_no_tom()
    {
        var handler = new SequenceHandler(HttpStatusCode.OK);
        Assert.NotNull(await AzureHd(handler).SynthesizeAsync("Haha, que demais!", CancellationToken.None));

        var ssml = Assert.Single(handler.Bodies);
        Assert.Contains("name='pt-BR-Thalita:DragonHDLatestNeural'", ssml);
        // A HD tira a entonação do texto: tom/velocidade forçados deixariam a fala travada.
        Assert.DoesNotContain("prosody", ssml);
        Assert.DoesNotContain("<lang", ssml);
        Assert.Contains("Haha, que demais!", ssml);
    }

    [Fact]
    public async Task Azure_hd_recusada_vai_pra_thalita_comum_e_nao_insiste()
    {
        var handler = new SequenceHandler(HttpStatusCode.BadRequest, HttpStatusCode.OK);
        var azure = AzureHd(handler);

        Assert.NotNull(await azure.SynthesizeAsync("oi", CancellationToken.None));
        Assert.Equal(2, handler.Bodies.Count);
        Assert.Contains("pt-BR-ThalitaMultilingualNeural", handler.Bodies[1]);
        Assert.Contains("pitch='+25%'", handler.Bodies[1]);  // na comum, o tom do robozinho continua valendo

        // Já sabe que a HD não existe aqui: a próxima frase vai direto na reserva.
        Assert.NotNull(await azure.SynthesizeAsync("tudo bem?", CancellationToken.None));
        Assert.Equal(3, handler.Bodies.Count);
        Assert.Contains("pt-BR-ThalitaMultilingualNeural", handler.Bodies[2]);
        Assert.Equal("pt-BR-ThalitaMultilingualNeural", azure.Voice);
    }

    [Fact]
    public async Task Azure_recusou_as_pausas_tenta_sem_elas_e_nao_insiste()
    {
        var handler = new SequenceHandler(HttpStatusCode.BadRequest, HttpStatusCode.OK);
        var azure = new AzureTextToSpeech(new SpeechOptions { AzureKey = "chave-azure" }, new HttpClient(handler),
            NullLogger<AzureTextToSpeech>.Instance);

        Assert.NotNull(await azure.SynthesizeAsync("Oi, tudo bem?", CancellationToken.None));
        Assert.Contains("mstts:silence", handler.Bodies[0]);
        Assert.DoesNotContain("mstts:silence", handler.Bodies[1]);
        Assert.Contains("pt-BR-ThalitaMultilingualNeural", handler.Bodies[1]);  // mesma voz, não trocou

        Assert.NotNull(await azure.SynthesizeAsync("E aí?", CancellationToken.None));
        Assert.DoesNotContain("mstts:silence", handler.Bodies[2]);
    }

    [Fact]
    public async Task Azure_hd_com_falha_passageira_usa_a_reserva_so_dessa_vez()
    {
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        var azure = AzureHd(handler);

        Assert.NotNull(await azure.SynthesizeAsync("oi", CancellationToken.None));
        Assert.Contains("pt-BR-ThalitaMultilingualNeural", handler.Bodies[1]);
        Assert.Equal("pt-BR-Thalita:DragonHDLatestNeural", azure.Voice);  // na próxima tenta a HD de novo
    }

    [Fact]
    public void Azure_encurta_a_pausa_da_virgula_e_das_pontas()
    {
        var ssml = AzureTextToSpeech.Ssml("Oi, tudo bem?", new SpeechOptions());
        Assert.Contains("xmlns:mstts='https://www.w3.org/2001/mstts'", ssml);
        Assert.Contains("<mstts:silence type='Comma-exact' value='90ms'/>", ssml);
        Assert.Contains("<mstts:silence type='Leading-exact' value='40ms'/>", ssml);
        Assert.Contains("<mstts:silence type='Tailing-exact' value='40ms'/>", ssml);
        // O silence vem antes do prosody, dentro da voz.
        Assert.True(ssml.IndexOf("mstts:silence", StringComparison.Ordinal) < ssml.IndexOf("<prosody", StringComparison.Ordinal));

        var semPausa = AzureTextToSpeech.Ssml("oi", new SpeechOptions { AzurePausaVirgula = "", AzurePausaPontas = "" });
        Assert.DoesNotContain("mstts:silence", semPausa);
    }

    [Fact]
    public void Azure_voz_comum_nao_precisa_forcar_a_lingua()
    {
        var ssml = AzureTextToSpeech.Ssml("oi", new SpeechOptions { AzureVoice = "pt-BR-FranciscaNeural", AzurePitch = "0%" });
        Assert.DoesNotContain("<lang", ssml);
        Assert.Contains("pitch='0%'", ssml);
    }

    [Fact]
    public async Task Azure_sem_chave_fica_desligada()
    {
        var azure = Azure(new FakeHandler(HttpStatusCode.OK, "{}"), key: "");
        Assert.False(azure.Ready);
        Assert.Null(await azure.SynthesizeAsync("oi", CancellationToken.None));
    }

    [Fact]
    public async Task Azure_falhou_cai_na_voz_local_e_o_nome_diz_qual_vale()
    {
        var azure = Azure(new FakeHandler(HttpStatusCode.Unauthorized, "{}"));
        var local = new FakeTts(Wav.FromPcm16([1, 0], 22050));
        var voz = new FallbackTextToSpeech(azure, new FallbackTextToSpeech(Google(new FakeHandler(HttpStatusCode.OK, "{}"), key: ""), local), "azure");

        Assert.NotNull(await voz.SynthesizeAsync("oi", CancellationToken.None));
        Assert.Equal(1, local.Calls);
        Assert.Equal("azure", voz.Name);
        var semAzure = new FallbackTextToSpeech(Azure(new FakeHandler(HttpStatusCode.OK, "{}"), key: ""),
            new FallbackTextToSpeech(Google(new FakeHandler(HttpStatusCode.OK, "{}"), key: ""), local), "azure");
        Assert.Equal("local", semAzure.Name);  // sem chave nenhuma: vale a voz do servidor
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

public class RisadaTests
{
    [Theory]
    [InlineData("Haha, que demais!", "Que demais!")]
    [InlineData("Que demais, hahaha!", "Que demais!")]
    [InlineData("Eita hehe, essa foi boa.", "Eita, essa foi boa.")]
    [InlineData("kkkk tá bom", "Tá bom")]
    [InlineData("HAHAHA", "")]
    public void Tira_a_risada_do_texto_da_voz(string texto, string esperado)
    {
        Assert.True(Laugh.Has(texto));
        Assert.Equal(esperado, Laugh.Strip(texto));
    }

    [Theory]
    [InlineData("Oi, tudo bem?")]
    [InlineData("Vou dar uma olhada na hora.")]
    [InlineData("Que horas são?")]
    public void Fala_sem_risada_fica_igual(string texto) => Assert.False(Laugh.Has(texto));
}
