using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        public string Name => "falso";
        public IBrain Create() => this;
        public void Reset() { }

        public async Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
        {
            Ouvido.Add(turn.Text);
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
        Assert.StartsWith(AlexaBridge.Context, cerebro.Ouvido.Single());
        Assert.EndsWith("como tá o tempo", cerebro.Ouvido.Single());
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
