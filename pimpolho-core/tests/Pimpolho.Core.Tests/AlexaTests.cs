using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Alexa;
using Pimpolho.Core.Brain;

namespace Pimpolho.Core.Tests;

public class AlexaVerificacaoTests
{
    private const string Skill = "amzn1.ask.skill.teste";
    private const string CertUrl = "https://s3.amazonaws.com/echo.api/echo-api-cert.pem";

    private static (RSA Key, X509Certificate2 Cert) NovoCertificado(string nome = "echo-api.amazon.com")
    {
        var key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={nome}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(nome);
        req.CertificateExtensions.Add(san.Build());
        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return (key, cert);
    }

    private static byte[] Pedido(string skill = Skill, DateTimeOffset? quando = null) => Encoding.UTF8.GetBytes(
        $$$$"""{"version":"1.0","session":{"application":{"applicationId":"{{{{skill}}}}"}},"request":{"type":"LaunchRequest","timestamp":"{{{{(quando ?? DateTimeOffset.UtcNow):yyyy-MM-ddTHH:mm:ssZ}}}}"}}""");

    private static AlexaVerifier Verificador(X509Certificate2 cert, bool confiavel = true) =>
        new(new AlexaOptions { SkillId = Skill }, _ => Task.FromResult(new X509Certificate2Collection(cert)), (_, _) => confiavel);

    private static string Assinar(RSA key, byte[] body) =>
        Convert.ToBase64String(key.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

    [Fact]
    public async Task Aceita_pedido_assinado_da_skill_certa()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido();
        Assert.Null(await Verificador(cert).CheckAsync(CertUrl, Assinar(key, body), body));
    }

    [Fact]
    public async Task Recusa_assinatura_errada()
    {
        var (_, cert) = NovoCertificado();
        var (outra, _) = NovoCertificado();
        var body = Pedido();
        Assert.NotNull(await Verificador(cert).CheckAsync(CertUrl, Assinar(outra, body), body));
    }

    [Fact]
    public async Task Recusa_corpo_mexido_depois_de_assinado()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido();
        var assinatura = Assinar(key, body);
        Assert.NotNull(await Verificador(cert).CheckAsync(CertUrl, assinatura, Pedido(skill: "amzn1.ask.skill.outra")));
    }

    [Fact]
    public async Task Recusa_outra_skill_mesmo_assinada()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido(skill: "amzn1.ask.skill.de-outra-pessoa");
        Assert.NotNull(await Verificador(cert).CheckAsync(CertUrl, Assinar(key, body), body));
    }

    [Fact]
    public async Task Recusa_pedido_velho()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido(quando: DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.NotNull(await Verificador(cert).CheckAsync(CertUrl, Assinar(key, body), body));
    }

    [Fact]
    public async Task Recusa_certificado_que_nao_e_da_amazon()
    {
        var (key, cert) = NovoCertificado("golpe.example.com");
        var body = Pedido();
        Assert.NotNull(await Verificador(cert).CheckAsync(CertUrl, Assinar(key, body), body));
    }

    [Fact]
    public async Task Recusa_cadeia_nao_confiavel()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido();
        Assert.NotNull(await Verificador(cert, confiavel: false).CheckAsync(CertUrl, Assinar(key, body), body));
    }

    [Theory]
    [InlineData("https://s3.amazonaws.com/echo.api/echo-api-cert.pem", true)]
    [InlineData("https://s3.amazonaws.com:443/echo.api/echo-api-cert.pem", true)]
    [InlineData("http://s3.amazonaws.com/echo.api/echo-api-cert.pem", false)]
    [InlineData("https://notamazon.com/echo.api/echo-api-cert.pem", false)]
    [InlineData("https://s3.amazonaws.com/EcHo.aPi/echo-api-cert.pem", false)]
    [InlineData("https://s3.amazonaws.com/invalid.path/echo-api-cert.pem", false)]
    [InlineData("https://s3.amazonaws.com:563/echo.api/echo-api-cert.pem", false)]
    public void Endereco_do_certificado_so_da_amazon(string url, bool valido) =>
        Assert.Equal(valido, AlexaVerifier.ValidCertUrl(url, out _));

    [Fact]
    public async Task Sem_skill_configurada_recusa_tudo()
    {
        var (key, cert) = NovoCertificado();
        var body = Pedido();
        var verificador = new AlexaVerifier(new AlexaOptions(), _ => Task.FromResult(new X509Certificate2Collection(cert)), (_, _) => true);
        Assert.NotNull(await verificador.CheckAsync(CertUrl, Assinar(key, body), body));
    }
}

public class AlexaConversaTests
{
    private sealed class CerebroFalso(Func<BrainTurn, IActionSink, Task> responder) : IBrainFactory, IBrain
    {
        public List<string> Ouvido { get; } = [];
        public List<string?> Canais { get; } = [];
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public async Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
            Canais.Add(turn.Canal);
            await responder(turn, sink);
        }
    }

    private static Task Fala(IActionSink sink, string texto) =>
        sink.SendActionAsync("falar", new JsonObject { ["texto"] = texto }, CancellationToken.None);

    private static AlexaBridge Ponte(CerebroFalso cerebro, double espera = 2) =>
        new(cerebro, new AlexaOptions { SkillId = "x", EsperaSegundos = espera }, NullLogger<AlexaBridge>.Instance);

    private static JsonElement Conversa(string texto) => JsonDocument.Parse(
        """{"request":{"type":"IntentRequest","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}").RootElement;

    private static JsonElement Tipo(string tipo, string? intent = null) => JsonDocument.Parse(intent is null
        ? $$$$"""{"request":{"type":"{{{{tipo}}}}"}}"""
        : $$$$"""{"request":{"type":"{{{{tipo}}}}","intent":{"name":"{{{{intent}}}}"}}}""").RootElement;

    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    [Fact]
    public async Task Abrir_o_pimpolho_cumprimenta_e_fica_ouvindo()
    {
        var r = await Ponte(new CerebroFalso((_, _) => Task.CompletedTask)).HandleAsync(Tipo("LaunchRequest"));
        Assert.Contains("Pode falar", Ssml(r));
        Assert.False(r["response"]!["shouldEndSession"]!.GetValue<bool>());
        Assert.NotNull(r["response"]!["reprompt"]);
    }

    [Fact]
    public async Task Conversa_passa_pro_cerebro_e_devolve_a_fala()
    {
        var cerebro = new CerebroFalso(async (_, sink) =>
        {
            await Fala(sink, "Tá fazendo 22 graus.");
            await sink.SendActionAsync("animar", new JsonObject { ["nome"] = "pular" }, CancellationToken.None);
            await Fala(sink, "Leva casaco & guarda-chuva.");
        });
        var r = await Ponte(cerebro).HandleAsync(Conversa("como tá o tempo"));
        Assert.Equal("<speak>Tá fazendo 22 graus. Leva casaco &amp; guarda-chuva.</speak>", Ssml(r));
        Assert.Equal("como tá o tempo", cerebro.Ouvido.Single());
        Assert.Equal(AlexaBridge.Canal, cerebro.Canais.Single());
    }

    [Fact]
    public async Task Risada_vira_texto_limpo_na_alexa()
    {
        var cerebro = new CerebroFalso((_, sink) => Fala(sink, "Haha, que fofo!"));
        var r = await Ponte(cerebro).HandleAsync(Conversa("oi"));
        Assert.DoesNotContain("aha", Ssml(r));
        Assert.Contains("Que fofo!", Ssml(r));
    }

    [Fact]
    public async Task Confirmacao_nao_acontece_pela_alexa()
    {
        var confirmou = true;
        var cerebro = new CerebroFalso(async (_, sink) =>
            confirmou = await sink.RequestConfirmationAsync("Mandar e-mail", "pra fulano", CancellationToken.None));
        var r = await Ponte(cerebro).HandleAsync(Conversa("manda um email"));
        Assert.False(confirmou);
        Assert.Contains("pelo app", Ssml(r));
    }

    [Fact]
    public async Task Resposta_demorada_fica_guardada_pro_e_ai()
    {
        var libera = new TaskCompletionSource();
        var cerebro = new CerebroFalso(async (turn, sink) =>
        {
            if (turn.Text.Contains("pesquisa")) { await libera.Task; await Fala(sink, "Achei três receitas."); }
            else await Fala(sink, "isso não devia aparecer");
        });
        var ponte = Ponte(cerebro, espera: 0.2);

        var primeira = await ponte.HandleAsync(Conversa("pesquisa uma receita"));
        Assert.Contains("e aí", Ssml(primeira));

        libera.SetResult();
        var depois = await ponte.HandleAsync(Conversa("e aí"));
        Assert.Contains("Achei três receitas.", Ssml(depois));
        Assert.Single(cerebro.Ouvido); // o "e aí" não virou pergunta nova
    }

    [Fact]
    public async Task Tchau_encerra_a_sessao()
    {
        var r = await Ponte(new CerebroFalso((_, _) => Task.CompletedTask)).HandleAsync(Tipo("IntentRequest", "AMAZON.StopIntent"));
        Assert.True(r["response"]!["shouldEndSession"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Fim_de_sessao_responde_vazio()
    {
        var r = await Ponte(new CerebroFalso((_, _) => Task.CompletedTask)).HandleAsync(Tipo("SessionEndedRequest"));
        Assert.Empty(r["response"]!.AsObject());
    }

    [Fact]
    public async Task Voz_escolhida_vai_no_ssml()
    {
        var ponte = new AlexaBridge(new CerebroFalso((_, _) => Task.CompletedTask),
            new AlexaOptions { Voz = "Camila" }, NullLogger<AlexaBridge>.Instance);
        Assert.Equal("<speak><voice name=\"Camila\">Oi</voice></speak>", Ssml(ponte.Speak("Oi", keepOpen: true)));
    }
}

public class AlexaVozDoPimpolhoTests
{
    private sealed class CerebroQueFala(string fala) : IBrainFactory, IBrain
    {
        public int Vezes { get; private set; }
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Vezes++;
            return sink.SendActionAsync("falar", new JsonObject { ["texto"] = fala }, ct);
        }
    }

    private sealed class VozFalsa
    {
        // A fala, o "Mais alguma coisa?" e os "hmm" são gerados em paralelo: lista com trava.
        private readonly List<string> _pedidos = [];
        public List<string> Pedidos { get { lock (_pedidos) return [.. _pedidos]; } }
        public bool Falha { get; set; }
        public bool Trava { get; set; }

        public async Task<byte[]?> Falar(string texto, CancellationToken ct)
        {
            lock (_pedidos) _pedidos.Add(texto);
            if (Trava) await Task.Delay(Timeout.Infinite, ct);
            return Falha ? null : Encoding.UTF8.GetBytes("mp3:" + texto);
        }
    }

    private const string Endereco = "https://pimpolho.exemplo";

    private static JsonElement Conversa(string texto) => JsonDocument.Parse(
        """{"request":{"type":"IntentRequest","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}").RootElement;

    private static (AlexaBridge Ponte, AlexaAudio Audio, VozFalsa Voz) Montar(IBrainFactory cerebro)
    {
        var audio = new AlexaAudio();
        var voz = new VozFalsa();
        return (new AlexaBridge(cerebro, new AlexaOptions { SkillId = "x", EsperaSegundos = 2 },
            NullLogger<AlexaBridge>.Instance, audio, voz.Falar), audio, voz);
    }

    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    private static List<string> Audios(string ssml) =>
        System.Text.RegularExpressions.Regex.Matches(ssml, @"<audio src=""https://pimpolho\.exemplo/alexa/audio/([^""]+)\.mp3""/>")
            .Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Resposta_sai_com_a_voz_da_thalita_em_mp3()
    {
        var (ponte, audio, voz) = Montar(new CerebroQueFala("Tô ótimo!"));
        var r = await ponte.HandleAsync(Conversa("como você tá"), Endereco);
        var ids = Audios(Ssml(r));
        Assert.Single(ids);
        Assert.Equal("mp3:Tô ótimo!", Encoding.UTF8.GetString(audio.Pegar(ids[0])!));
        Assert.Contains("Tô ótimo!", voz.Pedidos);
        // O "Mais alguma coisa?" também com a voz dele.
        Assert.Contains("<audio", r["response"]!["reprompt"]!["outputSpeech"]!["ssml"]!.ToString());
    }

    [Fact]
    public async Task Risada_vira_a_risadinha_do_pimpolho_antes_da_fala()
    {
        var (ponte, audio, voz) = Montar(new CerebroQueFala("Hahaha, que fofo!"));
        var ids = Audios(Ssml(await ponte.HandleAsync(Conversa("oi"), Endereco)));
        Assert.Equal(2, ids.Count);
        Assert.Contains(ids[0], AlexaAudio.Risadas);
        Assert.NotNull(audio.Pegar(ids[0]));
        Assert.DoesNotContain(voz.Pedidos, p => p.Contains("aha"));
    }

    [Fact]
    public async Task Sem_a_azure_vai_a_voz_da_alexa()
    {
        var (ponte, _, voz) = Montar(new CerebroQueFala("Tô ótimo!"));
        voz.Falha = true;
        var ssml = Ssml(await ponte.HandleAsync(Conversa("oi"), Endereco));
        Assert.Equal("<speak>Tô ótimo!</speak>", ssml);
    }

    [Fact]
    public async Task Azure_lenta_nao_estoura_o_tempo_da_alexa()
    {
        var (ponte, _, voz) = Montar(new CerebroQueFala("Tô ótimo!"));
        voz.Trava = true;
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var ssml = Ssml(await ponte.HandleAsync(Conversa("oi"), Endereco));
        Assert.Equal("<speak>Tô ótimo!</speak>", ssml);
        Assert.True(relogio.Elapsed < AlexaBridge.EsperaVoz + TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Frase_repetida_reaproveita_o_audio()
    {
        var (ponte, _, voz) = Montar(new CerebroQueFala("x"));
        var launch = JsonDocument.Parse("""{"request":{"type":"LaunchRequest"}}""").RootElement;
        await ponte.HandleAsync(launch, Endereco);
        await ponte.HandleAsync(launch, Endereco);
        Assert.Equal(1, voz.Pedidos.Count(p => p == "Oi! Pode falar."));
    }

    [Theory]
    [InlineData("tchau", true)]
    [InlineData("Sair", true)]
    [InlineData("pode sair", true)]
    [InlineData("chega por hoje", true)]
    [InlineData("tchau pimpolho", true)]
    [InlineData("fecha o pimpolho", true)]
    [InlineData("para de falar disso", false)]
    [InlineData("sair pra comer onde", false)]
    [InlineData("como você tá", false)]
    [InlineData("valeu", false)]
    [InlineData("falou", false)]
    public void Reconhece_quando_o_dono_quer_sair(string frase, bool sai) =>
        Assert.Equal(sai, AlexaBridge.Saindo(frase));

    [Fact]
    public async Task Falar_sair_fecha_sem_perguntar_pro_cerebro()
    {
        var cerebro = new CerebroQueFala("não devia");
        var (ponte, _, _) = Montar(cerebro);
        var r = await ponte.HandleAsync(Conversa("sair"), Endereco);
        Assert.True(r["response"]!["shouldEndSession"]!.GetValue<bool>());
        Assert.Equal(0, cerebro.Vezes);
    }

    [Fact]
    public void Fala_guardada_some_depois_de_uns_minutos()
    {
        var agora = DateTimeOffset.UtcNow;
        var audio = new AlexaAudio(() => agora);
        var id = audio.Guardar("oi", [1, 2, 3]);
        Assert.NotNull(audio.Pegar(id));
        Assert.Null(audio.Pegar("nao-existe"));
        agora += AlexaAudio.Validade + TimeSpan.FromSeconds(1);
        Assert.Null(audio.Pegar(id));
    }

    [Fact]
    public void Risadinhas_vem_junto_no_servidor_em_mp3()
    {
        foreach (var risada in AlexaAudio.Risadas)
        {
            var mp3 = new AlexaAudio().Pegar(risada);
            Assert.NotNull(mp3);
            Assert.True(mp3!.Length > 1000);
            Assert.Equal(0xFF, mp3[0]); // começo de quadro MP3 (sem ID3)
        }
    }
}

public class AlexaEnderecoTests
{
    private sealed class Factory(string skill) : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Speech:Enabled", "false");
            builder.UseSetting("Alexa:SkillId", skill);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    [Fact]
    public async Task Echo_busca_a_risadinha_pelo_servidor()
    {
        using var factory = new Factory("amzn1.ask.skill.teste");
        var resposta = await factory.CreateClient().GetAsync("/alexa/audio/risada-1.mp3");
        Assert.Equal(System.Net.HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("audio/mpeg", resposta.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Pedido_sem_assinatura_da_amazon_e_recusado()
    {
        using var factory = new Factory("amzn1.ask.skill.teste");
        var resposta = await factory.CreateClient().PostAsync("/alexa",
            new StringContent("""{"request":{"type":"LaunchRequest"}}""", Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    [Fact]
    public async Task Sem_skill_configurada_nada_da_alexa_existe()
    {
        using var factory = new Factory("");
        var client = factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync("/alexa/audio/risada-1.mp3")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.PostAsync("/alexa", new StringContent("{}"))).StatusCode);
    }
}

public class AlexaRapidaTests
{
    private sealed class Cerebro(Func<BrainTurn, IActionSink, Task> responder) : IBrainFactory, IBrain
    {
        public int Criados { get; private set; }
        public List<string> Ouvido { get; } = [];
        public string Name => "falso";
        public IBrain Create() { Criados++; return this; }
        public void Reset() { }

        public Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
            return responder(turn, sink);
        }
    }

    private static Task Fala(IActionSink sink, string texto) =>
        sink.SendActionAsync("falar", new JsonObject { ["texto"] = texto }, CancellationToken.None);

    private static AlexaBridge Ponte(IBrainFactory cerebro, double espera = 5) =>
        new(cerebro, new AlexaOptions { SkillId = "x", EsperaSegundos = espera }, NullLogger<AlexaBridge>.Instance);

    private static JsonElement Conversa(string texto) => JsonDocument.Parse(
        """{"request":{"type":"IntentRequest","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}").RootElement;

    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    [Fact]
    public async Task Responde_assim_que_ele_fala_sem_esperar_o_resto_do_turno()
    {
        var cerebro = new Cerebro(async (_, sink) =>
        {
            await Fala(sink, "Tô ótimo!");
            await Task.Delay(TimeSpan.FromSeconds(4));  // anotando memória, etc.
        });
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var r = await Ponte(cerebro).HandleAsync(Conversa("como você tá"));
        Assert.Contains("Tô ótimo!", Ssml(r));
        Assert.True(relogio.Elapsed < TimeSpan.FromSeconds(2.5), $"demorou {relogio.Elapsed}");
    }

    [Fact]
    public async Task Abrir_o_pimpolho_ja_acorda_o_cerebro()
    {
        var cerebro = new Cerebro((_, _) => Task.CompletedTask);
        await Ponte(cerebro).HandleAsync(JsonDocument.Parse("""{"request":{"type":"LaunchRequest"}}""").RootElement);
        for (var i = 0; i < 50 && cerebro.Criados == 0; i++) await Task.Delay(20);
        Assert.Equal(1, cerebro.Criados);
    }

    private static Cerebro PedeProjeto(List<bool> respostas) => new(async (turn, sink) =>
    {
        await Fala(sink, "Bora!");
        var ok = await sink.RequestConfirmationAsync("Registrar pedido de projeto?",
            "titulo: Site da padaria\ndescricao: um site simples", CancellationToken.None);
        respostas.Add(ok);
        await Fala(sink, ok ? "Anotado, já pedi pro agente." : "Beleza, deixei quieto.");
    });

    [Fact]
    public async Task Confirma_projeto_falando_sim()
    {
        var respostas = new List<bool>();
        var ponte = Ponte(PedeProjeto(respostas));
        var pergunta = Ssml(await ponte.HandleAsync(Conversa("faz um site pra padaria")));
        Assert.Contains("Bora!", pergunta);
        Assert.Contains("Site da padaria", pergunta);
        Assert.Contains("sim ou não", pergunta);

        var depois = Ssml(await ponte.HandleAsync(Conversa("sim, pode fazer")));
        Assert.Equal([true], respostas);
        Assert.Contains("Anotado", depois);
    }

    [Fact]
    public async Task Qualquer_outra_resposta_nao_confirma()
    {
        var respostas = new List<bool>();
        var ponte = Ponte(PedeProjeto(respostas));
        await ponte.HandleAsync(Conversa("faz um site pra padaria"));
        var depois = Ssml(await ponte.HandleAsync(Conversa("não, espera")));
        Assert.Equal([false], respostas);
        Assert.Contains("deixei quieto", depois);
    }

    [Fact]
    public async Task Fechar_a_alexa_no_meio_da_confirmacao_e_nao()
    {
        var respostas = new List<bool>();
        var ponte = Ponte(PedeProjeto(respostas));
        await ponte.HandleAsync(Conversa("faz um site pra padaria"));
        await ponte.HandleAsync(JsonDocument.Parse("""{"request":{"type":"SessionEndedRequest"}}""").RootElement);
        for (var i = 0; i < 50 && respostas.Count == 0; i++) await Task.Delay(20);
        Assert.Equal([false], respostas);
    }

    [Theory]
    [InlineData("sim", true)]
    [InlineData("pode", true)]
    [InlineData("Pode fazer", true)]
    [InlineData("confirmo", true)]
    [InlineData("manda ver", true)]
    [InlineData("não", false)]
    [InlineData("sim não espera", false)]
    [InlineData("o que é isso", false)]
    public void Entende_o_sim_falado(string frase, bool sim) => Assert.Equal(sim, AlexaBridge.Sim(frase));
}

public class AlexaPenteFinoTests
{
    private sealed class Cerebro(Func<BrainTurn, IActionSink, Task> responder) : IBrainFactory, IBrain
    {
        public List<string> Ouvido { get; } = [];
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
            return responder(turn, sink);
        }
    }

    private static Task Fala(IActionSink sink, string texto) =>
        sink.SendActionAsync("falar", new JsonObject { ["texto"] = texto }, CancellationToken.None);

    private static AlexaBridge Ponte(IBrainFactory cerebro, double espera = 3) =>
        new(cerebro, new AlexaOptions { SkillId = "x", EsperaSegundos = espera }, NullLogger<AlexaBridge>.Instance);

    private static JsonElement Conversa(string texto) => JsonDocument.Parse(
        """{"request":{"type":"IntentRequest","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}").RootElement;

    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    [Fact]
    public void Cerebro_sabe_que_e_pela_alexa_sem_sujar_o_que_o_dono_disse()
    {
        var formatado = StatusFormatter.Format(new BrainTurn("como tá o tempo", null, AlexaBridge.Canal));
        Assert.Contains("<canal>alexa:", formatado);
        Assert.Contains("Não use painel", formatado);
        Assert.Contains("<usuario>como tá o tempo</usuario>", formatado);
        Assert.DoesNotContain("<canal>", StatusFormatter.Format(new BrainTurn("oi", null)));
    }

    [Fact]
    public void Registro_da_conversa_marca_o_que_veio_pela_alexa()
    {
        Assert.Equal("(pela Alexa) troca o chapéu", new BrainTurn("troca o chapéu", null, AlexaBridge.Canal).Registro);
        Assert.Equal("troca o chapéu", new BrainTurn("troca o chapéu", null).Registro);
    }

    [Fact]
    public async Task Confirmacao_que_chega_depois_da_resposta_e_perguntada_na_proxima()
    {
        var respostas = new List<bool>();
        var cerebro = new Cerebro(async (_, sink) =>
        {
            await Fala(sink, "Bora!");
            await Task.Delay(1200);  // o resto do JSON (o pedido) chega depois da folga
            var ok = await sink.RequestConfirmationAsync("Registrar pedido de projeto?", "titulo: Site da padaria", CancellationToken.None);
            respostas.Add(ok);
            await Fala(sink, ok ? "Anotado!" : "Deixei quieto.");
        });
        var ponte = Ponte(cerebro);
        Assert.Contains("Bora!", Ssml(await ponte.HandleAsync(Conversa("faz um site pra padaria"))));
        await Task.Delay(1500);

        // Seja lá o que ele disser agora, primeiro vem a pergunta (um "sim" adiantado não vale).
        var pergunta = Ssml(await ponte.HandleAsync(Conversa("sim")));
        Assert.Contains("Site da padaria", pergunta);
        Assert.Empty(respostas);

        Assert.Contains("Anotado!", Ssml(await ponte.HandleAsync(Conversa("pode"))));
        Assert.Equal([true], respostas);
        Assert.Single(cerebro.Ouvido);
    }

    [Fact]
    public async Task Pergunta_nova_espera_a_anterior_que_ainda_ia_pedir_confirmacao()
    {
        var respostas = new List<bool>();
        var cerebro = new Cerebro(async (turn, sink) =>
        {
            if (turn.Text != "faz um site") { await Fala(sink, "Outra coisa."); return; }
            await Fala(sink, "Bora!");
            await Task.Delay(900);
            respostas.Add(await sink.RequestConfirmationAsync("Registrar pedido de projeto?", "titulo: Site", CancellationToken.None));
        });
        var ponte = Ponte(cerebro);
        await ponte.HandleAsync(Conversa("faz um site"));
        var r = Ssml(await ponte.HandleAsync(Conversa("e o tempo hoje")));
        Assert.Contains("Site", r);
        Assert.Contains("sim ou não", r);
    }

    [Fact]
    public async Task Pergunta_nova_enquanto_pensava_na_anterior_nao_some_calada()
    {
        var libera = new TaskCompletionSource();
        var cerebro = new Cerebro(async (turn, sink) =>
        {
            await libera.Task;
            await Fala(sink, "Resposta da primeira.");
        });
        var ponte = Ponte(cerebro, espera: 0.2);
        Assert.Contains("e aí", Ssml(await ponte.HandleAsync(Conversa("pesquisa uma coisa longa"))));
        libera.SetResult();
        var r = Ssml(await ponte.HandleAsync(Conversa("qual a capital da frança")));
        Assert.Contains("Resposta da primeira.", r);
        Assert.Contains("repete a nova", r);
    }

    [Fact]
    public async Task Alarme_pela_alexa_avisa_que_so_toca_no_app()
    {
        var cerebro = new Cerebro(async (_, sink) =>
        {
            await Fala(sink, "Pronto, te acordo às sete!");
            await sink.SendActionAsync("alarme", new JsonObject { ["tipo"] = "alarme", ["horario"] = "07:00" }, CancellationToken.None);
        });
        var r = Ssml(await Ponte(cerebro).HandleAsync(Conversa("me acorda às sete")));
        Assert.Contains("só consigo pôr pelo app", r);
        Assert.Contains("alarme, timer e lembrete", StatusFormatter.Format(new BrainTurn("x", null, AlexaBridge.Canal)).ToLowerInvariant());
    }

    [Fact]
    public async Task Sem_tempo_pra_voz_da_azure_vai_direto_a_voz_da_alexa()
    {
        var pedidos = 0;
        var ponte = new AlexaBridge(new Cerebro((_, _) => Task.CompletedTask), new AlexaOptions { SkillId = "x" },
            NullLogger<AlexaBridge>.Instance, new AlexaAudio(), (_, _) => { pedidos++; return Task.FromResult<byte[]?>([1]); });
        var r = await ponte.SpeakAsync("Oi", true, "https://x", DateTime.UtcNow + TimeSpan.FromSeconds(0.2));
        Assert.Equal("<speak>Oi</speak>", Ssml(r));
        Assert.Equal(0, pedidos);
    }
}

public class AlexaCertificadoRenovadoTests
{
    [Fact]
    public async Task Certificado_vencido_no_cache_e_buscado_de_novo()
    {
        const string skill = "amzn1.ask.skill.teste";
        static (RSA, X509Certificate2) Cert(DateTimeOffset de, DateTimeOffset ate)
        {
            var key = RSA.Create(2048);
            var req = new CertificateRequest("CN=echo-api.amazon.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return (key, req.CreateSelfSigned(de, ate));
        }
        var agora = DateTimeOffset.UtcNow;
        var (velhaChave, velho) = Cert(agora.AddDays(-1), agora.AddDays(1));
        var (novaChave, novo) = Cert(agora.AddDays(-1), agora.AddDays(30));
        var buscas = 0;
        var verificador = new AlexaVerifier(new AlexaOptions { SkillId = skill },
            _ => Task.FromResult(new X509Certificate2Collection(++buscas == 1 ? velho : novo)), (_, _) => true, () => agora);

        byte[] Corpo() => Encoding.UTF8.GetBytes(
            """{"session":{"application":{"applicationId":"amzn1.ask.skill.teste"}},"request":{"type":"LaunchRequest","timestamp":""" +
            JsonSerializer.Serialize(agora.ToString("yyyy-MM-ddTHH:mm:ssZ")) + "}}");
        string Assina(RSA k, byte[] b) => Convert.ToBase64String(k.SignData(b, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        const string url = "https://s3.amazonaws.com/echo.api/echo-api-cert.pem";

        var corpo = Corpo();
        Assert.Null(await verificador.CheckAsync(url, Assina(velhaChave, corpo), corpo));
        agora = agora.AddDays(2);  // a Amazon trocou o certificado
        corpo = Corpo();
        Assert.Null(await verificador.CheckAsync(url, Assina(novaChave, corpo), corpo));
        Assert.Equal(2, buscas);
    }
}

public class AlexaPontaAPontaTests
{
    private const string Skill = "amzn1.ask.skill.teste";
    private static readonly RSA Chave = RSA.Create(2048);

    private sealed class Factory : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Speech:Enabled", "false");
            builder.UseSetting("Alexa:SkillId", Skill);
            builder.ConfigureTestServices(services =>
            {
                // O certificado "da Amazon" é de mentira, mas a conta da assinatura é a de verdade.
                var req = new CertificateRequest("CN=echo-api.amazon.com", Chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                services.AddSingleton(new AlexaVerifier(new AlexaOptions { SkillId = Skill },
                    _ => Task.FromResult(new X509Certificate2Collection(cert)), (_, _) => true));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    private static async Task<JsonNode> Mandar(HttpClient client, string request)
    {
        var corpo = Encoding.UTF8.GetBytes(
            """{"version":"1.0","session":{"new":true,"application":{"applicationId":"amzn1.ask.skill.teste"}},"request":""" + request + "}");
        var msg = new HttpRequestMessage(HttpMethod.Post, "/alexa") { Content = new ByteArrayContent(corpo) };
        msg.Headers.Add("SignatureCertChainUrl", "https://s3.amazonaws.com/echo.api/echo-api-cert.pem");
        msg.Headers.Add("Signature-256", Convert.ToBase64String(Chave.SignData(corpo, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
        var resposta = await client.SendAsync(msg);
        Assert.Equal(System.Net.HttpStatusCode.OK, resposta.StatusCode);
        return JsonNode.Parse(await resposta.Content.ReadAsStringAsync())!;
    }

    private static string Intencao(string texto) =>
        "{\"type\":\"IntentRequest\",\"timestamp\":" + Agora() +
        ",\"intent\":{\"name\":\"ConversaIntent\",\"slots\":{\"texto\":{\"name\":\"texto\",\"value\":" +
        JsonSerializer.Serialize(texto) + "}}}}";

    private static string Agora() => JsonSerializer.Serialize(DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"));

    [Fact]
    public async Task Abre_conversa_e_fecha_como_a_echo_faria()
    {
        using var factory = new Factory();
        var client = factory.CreateClient();

        var oi = await Mandar(client, $$"""{"type":"LaunchRequest","timestamp":{{Agora()}}}""");
        Assert.Contains("Pode falar", oi["response"]!["outputSpeech"]!["ssml"]!.ToString());
        Assert.False(oi["response"]!["shouldEndSession"]!.GetValue<bool>());

        var conversa = await Mandar(client, Intencao("oi pimpolho"));
        var fala = conversa["response"]!["outputSpeech"]!["ssml"]!.ToString();
        Assert.StartsWith("<speak>", fala);
        Assert.True(fala.Length > "<speak></speak>".Length);

        var tchau = await Mandar(client, Intencao("tchau"));
        Assert.True(tchau["response"]!["shouldEndSession"]!.GetValue<bool>());

        var fim = await Mandar(client, $$"""{"type":"SessionEndedRequest","timestamp":{{Agora()}},"reason":"USER_INITIATED"}""");
        Assert.Empty(fim["response"]!.AsObject());
    }
}

public class AlexaSemSumirTests
{
    private sealed class Cerebro(Func<BrainTurn, IActionSink, Task> responder) : IBrainFactory, IBrain
    {
        public List<string> Ouvido { get; } = [];
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
            return responder(turn, sink);
        }
    }

    private static Task Fala(IActionSink sink, string texto) =>
        sink.SendActionAsync("falar", new JsonObject { ["texto"] = texto }, CancellationToken.None);

    private static JsonElement Intent(string nome) => JsonDocument.Parse(
        "{\"request\":{\"type\":\"IntentRequest\",\"intent\":{\"name\":" + JsonSerializer.Serialize(nome) + "}}}").RootElement;

    private static JsonElement Conversa(string texto) => JsonDocument.Parse(
        """{"context":{"System":{"apiEndpoint":"https://api.amazonalexa.com","apiAccessToken":"tok"}},"request":{"type":"IntentRequest","requestId":"req-1","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}").RootElement;

    private static bool Fica(JsonObject r) => !r["response"]!["shouldEndSession"]!.GetValue<bool>();
    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    [Fact]
    public async Task Cancela_no_meio_do_papo_nao_vai_embora()
    {
        var ponte = new AlexaBridge(new Cerebro((_, _) => Task.CompletedTask), new AlexaOptions(), NullLogger<AlexaBridge>.Instance);
        var r = await ponte.HandleAsync(Intent("AMAZON.CancelIntent"));
        Assert.True(Fica(r));
        Assert.Contains("deixa pra lá", Ssml(r));
    }

    [Fact]
    public async Task Sim_e_nao_fora_de_confirmacao_viram_conversa()
    {
        var cerebro = new Cerebro((turn, sink) => Fala(sink, turn.Text == "sim" ? "Então bora!" : "Tranquilo."));
        var ponte = new AlexaBridge(cerebro, new AlexaOptions(), NullLogger<AlexaBridge>.Instance);
        var sim = await ponte.HandleAsync(Intent("AMAZON.YesIntent"));
        Assert.Contains("Então bora!", Ssml(sim));
        Assert.True(Fica(sim));
        var nao = await ponte.HandleAsync(Intent("AMAZON.NoIntent"));
        Assert.Contains("Tranquilo.", Ssml(nao));
        Assert.True(Fica(nao));
        Assert.Equal(["sim", "não"], cerebro.Ouvido);
    }

    [Fact]
    public async Task Pensando_demorado_solta_um_hmm_com_a_voz_dele()
    {
        var pedidos = new List<(string Url, string Corpo, string? Auth)>();
        var audio = new AlexaAudio();
        var cerebro = new Cerebro(async (_, sink) => { await Task.Delay(1800); await Fala(sink, "Achei!"); });
        var ponte = new AlexaBridge(cerebro, new AlexaOptions { EsperaSegundos = 5 }, NullLogger<AlexaBridge>.Instance, audio,
            (texto, _) => Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes(texto)),
            async req =>
            {
                pedidos.Add((req.RequestUri!.ToString(), await req.Content!.ReadAsStringAsync(), req.Headers.Authorization?.ToString()));
                return new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            });
        await ponte.HandleAsync(JsonDocument.Parse("""{"request":{"type":"LaunchRequest"}}""").RootElement, "https://pimpolho.exemplo");
        for (var i = 0; i < 50 && AlexaBridge.Hmms.Any(h => audio.JaTem(h) is null); i++) await Task.Delay(20);

        var r = await ponte.HandleAsync(Conversa("pesquisa uma coisa"), "https://pimpolho.exemplo");
        Assert.Contains("<audio", Ssml(r));
        var hmm = Assert.Single(pedidos);
        Assert.Equal("https://api.amazonalexa.com/v1/directives", hmm.Url);
        Assert.Equal("Bearer tok", hmm.Auth);
        Assert.Contains("VoicePlayer.Speak", hmm.Corpo);
        Assert.Contains("req-1", hmm.Corpo);
        Assert.Contains("https://pimpolho.exemplo/alexa/audio/", hmm.Corpo);
    }

    [Fact]
    public async Task Resposta_rapida_nao_tem_hmm()
    {
        var pedidos = 0;
        var cerebro = new Cerebro((_, sink) => Fala(sink, "Oi!"));
        var ponte = new AlexaBridge(cerebro, new AlexaOptions(), NullLogger<AlexaBridge>.Instance, new AlexaAudio(),
            (texto, _) => Task.FromResult<byte[]?>([1]),
            _ => { pedidos++; return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NoContent)); });
        await ponte.HandleAsync(Conversa("oi"), "https://pimpolho.exemplo");
        Assert.Equal(0, pedidos);
    }
}

public class AlexaSoAcabaNaDespedidaTests
{
    private sealed class Cerebro : IBrainFactory, IBrain
    {
        public List<string> Ouvido { get; } = [];
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
            return sink.SendActionAsync("falar", new JsonObject { ["texto"] = "Dorme bem, até amanhã!" }, ct);
        }
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    private static JsonElement Conversa(string texto) => Json(
        """{"request":{"type":"IntentRequest","intent":{"name":"ConversaIntent","slots":{"texto":{"name":"texto","value":""" + JsonSerializer.Serialize(texto) + "}}}}}");

    private static AlexaBridge Ponte(Cerebro c) => new(c, new AlexaOptions(), NullLogger<AlexaBridge>.Instance);
    private static bool Fecha(JsonObject r) => r["response"]!["shouldEndSession"]!.GetValue<bool>();
    private static string Ssml(JsonObject r) => r["response"]!["outputSpeech"]!["ssml"]!.ToString();

    [Theory]
    [InlineData("tchau", true)]
    [InlineData("então tchau pimpolho até amanhã", true)]
    [InlineData("até amanhã", true)]
    [InlineData("vou dormir", true)]
    [InlineData("beleza vou nessa", true)]
    [InlineData("valeu pimpolho", true)]
    [InlineData("boa noite pimpolho", true)]
    [InlineData("valeu", false)]
    [InlineData("boa noite", false)]
    [InlineData("o que eu faço até amanhã de manhã", false)]
    [InlineData("vou dormir tarde hoje, me ajuda a planejar", true)]
    [InlineData("como você tá", false)]
    public void Reconhece_despedida(string frase, bool despede) => Assert.Equal(despede, AlexaBridge.Despedida(frase));

    [Fact]
    public async Task Despedida_ele_responde_e_fecha()
    {
        var cerebro = new Cerebro();
        var r = await Ponte(cerebro).HandleAsync(Conversa("vou dormir, até amanhã"));
        Assert.True(Fecha(r));
        Assert.Contains("Dorme bem", Ssml(r));
        Assert.Single(cerebro.Ouvido);  // a despedida passou pelo cérebro (ele sabe que o dono foi)
    }

    [Fact]
    public async Task Conversa_comum_continua_aberta()
    {
        var r = await Ponte(new Cerebro()).HandleAsync(Conversa("valeu"));
        Assert.False(Fecha(r));
    }

    [Fact]
    public async Task Fechou_por_silencio_volta_como_continuacao()
    {
        var ponte = Ponte(new Cerebro());
        await ponte.HandleAsync(Json("""{"request":{"type":"SessionEndedRequest","reason":"EXCEEDED_MAX_REPROMPTS"}}"""));
        Assert.Contains("Voltei", Ssml(await ponte.HandleAsync(Json("""{"request":{"type":"LaunchRequest"}}"""))));
        Assert.Contains("Oi!", Ssml(await ponte.HandleAsync(Json("""{"request":{"type":"LaunchRequest"}}"""))));
    }

    [Fact]
    public async Task Fechou_porque_o_dono_mandou_abre_do_zero()
    {
        var ponte = Ponte(new Cerebro());
        await ponte.HandleAsync(Json("""{"request":{"type":"SessionEndedRequest","reason":"USER_INITIATED"}}"""));
        Assert.Contains("Oi!", Ssml(await ponte.HandleAsync(Json("""{"request":{"type":"LaunchRequest"}}"""))));
    }

    [Fact]
    public void Cerebro_sabe_que_so_acaba_na_despedida_do_dono()
    {
        Assert.Contains("só acaba quando o dono se despedir",
            StatusFormatter.Format(new BrainTurn("oi", null, AlexaBridge.Canal)));
    }
}
