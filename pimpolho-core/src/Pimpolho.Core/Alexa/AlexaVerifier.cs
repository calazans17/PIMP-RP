using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Pimpolho.Core.Alexa;

/// <summary>Seção "Alexa" do appsettings (ou ALEXA_SKILL_ID no .env).</summary>
public sealed class AlexaOptions
{
    /// <summary>Id da skill (amzn1.ask.skill...). Vazio = /alexa desligado.</summary>
    public string SkillId { get; set; } = "";
    /// <summary>Voz da Alexa pra ele (ex: Camila, Vitoria, Thiago). Vazia = a voz normal da Alexa.</summary>
    public string Voz { get; set; } = "";
    /// <summary>A Alexa espera 8 s no máximo: depois disso a resposta fica guardada pro "e aí?".</summary>
    /// <remarks>5 s pro cérebro + até 2,5 s pra voz da Thalita.</remarks>
    public double EsperaSegundos { get; set; } = 5.0;
    /// <summary>Fala com a voz do Pimpolho (Thalita da Azure) em vez da voz da Alexa.</summary>
    public bool VozDoPimpolho { get; set; } = true;
    /// <summary>Endereço público do servidor (https://...). Vazio = o mesmo por onde a Alexa chamou.</summary>
    public string EnderecoPublico { get; set; } = "";
}

/// <summary>
/// Confere que o pedido veio mesmo da Amazon e da skill do dono, do jeito que a Amazon
/// pede pra endpoint próprio: certificado da Amazon (baixado do endereço oficial dela),
/// assinatura do corpo, horário recente e o id da skill. O /alexa fica aberto na
/// internet: sem isso qualquer um conversaria com o Pimpolho (e gastaria a assinatura).
/// </summary>
public sealed class AlexaVerifier(
    AlexaOptions options,
    Func<Uri, Task<X509Certificate2Collection>> fetchChain,
    Func<X509Certificate2, X509Certificate2Collection, bool>? chainIsTrusted = null,
    Func<DateTimeOffset>? clock = null)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(150);
    private readonly ConcurrentDictionary<string, X509Certificate2Collection> _chains = new();
    private readonly Func<X509Certificate2, X509Certificate2Collection, bool> _trusted = chainIsTrusted ?? DefaultTrust;
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>null = tudo certo; senão, o motivo da recusa (vai pro log).</summary>
    public async Task<string?> CheckAsync(string? certUrl, string? signature, byte[] body)
    {
        if (string.IsNullOrWhiteSpace(options.SkillId)) return "skill não configurada";
        if (!ValidCertUrl(certUrl, out var url)) return "endereço do certificado inválido";
        if (string.IsNullOrWhiteSpace(signature)) return "sem assinatura";

        X509Certificate2Collection chain;
        try
        {
            chain = _chains.TryGetValue(url.ToString(), out var cached) && cached.Count > 0 && _now() <= cached[0].NotAfter
                ? cached
                : await fetchChain(url);
        }
        catch (Exception ex)
        {
            return "não baixei o certificado: " + ex.Message;
        }
        if (chain.Count == 0) return "certificado vazio";
        var leaf = chain[0];
        var now = _now();
        if (now < leaf.NotBefore || now > leaf.NotAfter) return "certificado fora da validade";
        if (!leaf.GetNameInfo(X509NameType.DnsName, false).Equals("echo-api.amazon.com", StringComparison.OrdinalIgnoreCase)
            && !SubjectAltNames(leaf).Contains("echo-api.amazon.com"))
            return "certificado não é da Alexa";
        if (!_trusted(leaf, chain)) return "certificado não confiável";
        _chains[url.ToString()] = chain;

        using (var rsa = leaf.GetRSAPublicKey())
        {
            byte[] sig;
            try { sig = Convert.FromBase64String(signature); }
            catch (FormatException) { return "assinatura ilegível"; }
            if (rsa is null || !rsa.VerifyData(body, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return "assinatura não confere";
        }

        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var stamp = root.GetProperty("request").GetProperty("timestamp").GetDateTimeOffset();
            if ((now - stamp).Duration() > MaxAge) return "pedido velho";
            var appId = root.TryGetProperty("session", out var session)
                ? session.GetProperty("application").GetProperty("applicationId").GetString()
                : root.GetProperty("context").GetProperty("System").GetProperty("application").GetProperty("applicationId").GetString();
            if (!string.Equals(appId, options.SkillId.Trim(), StringComparison.Ordinal)) return "skill de outra pessoa";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return "pedido mal formado";
        }
        return null;
    }

    /// <summary>A Amazon só publica o certificado em https://s3.amazonaws.com/echo.api/...</summary>
    public static bool ValidCertUrl(string? raw, out Uri url)
    {
        url = null!;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var parsed)) return false;
        var path = Uri.UnescapeDataString(parsed.AbsolutePath);
        if (parsed.Scheme != "https" || !parsed.Host.Equals("s3.amazonaws.com", StringComparison.OrdinalIgnoreCase)
            || parsed.Port != 443 || !path.StartsWith("/echo.api/", StringComparison.Ordinal) || path.Contains("/../"))
            return false;
        url = parsed;
        return true;
    }

    private static HashSet<string> SubjectAltNames(X509Certificate2 cert)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ext in cert.Extensions)
            if (ext is X509SubjectAlternativeNameExtension san)
                foreach (var dns in san.EnumerateDnsNames()) names.Add(dns);
        return names;
    }

    private static bool DefaultTrust(X509Certificate2 leaf, X509Certificate2Collection chain)
    {
        using var builder = new X509Chain();
        builder.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        foreach (var cert in chain.Skip(1)) builder.ChainPolicy.ExtraStore.Add(cert);
        return builder.Build(leaf);
    }

    /// <summary>Baixa a cadeia de certificados (PEM) do endereço oficial da Amazon.</summary>
    public static Func<Uri, Task<X509Certificate2Collection>> HttpFetcher(HttpClient http) => async url =>
    {
        var pem = await http.GetStringAsync(url);
        var chain = new X509Certificate2Collection();
        chain.ImportFromPem(pem);
        return chain;
    };
}
