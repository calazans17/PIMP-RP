using System.Security;
using System.Text;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Voz da Microsoft (Azure Speech, plano Free F0: 500 mil letras por mês, sem cobrar).
/// A Thalita HD é a mais natural (emoção e entonação pelo contexto); se a região ou o plano
/// não tiver ela, cai na Thalita comum, com o tom mais agudo feito pela própria Azure (prosody). Só liga com a chave (AZURE_SPEECH_KEY no
/// servidor; nunca no repositório nem na conversa).
/// </summary>
public sealed class AzureTextToSpeech(SpeechOptions options, HttpClient http, ILogger<AzureTextToSpeech> logger)
    : ITextToSpeech
{
    public bool Ready => !string.IsNullOrWhiteSpace(options.AzureKey) && !string.IsNullOrWhiteSpace(options.AzureRegion);

    public string Url => $"https://{options.AzureRegion.Trim()}.tts.speech.microsoft.com/cognitiveservices/v1";

    /// <summary>
    /// A principal foi recusada como "não existe aqui" (400/404: a voz HD não está nessa região
    /// ou plano): daí pra frente vai direto na reserva, sem gastar um pedido perdido por frase.
    /// </summary>
    private volatile bool _mainRefused;

    /// <summary>Pausas curtas ligadas (desliga sozinho se a Azure recusar o SSML com elas).</summary>
    private volatile bool _pauses = true;

    /// <summary>A voz que vale agora: a principal, ou a reserva depois que a principal foi recusada.</summary>
    public string Voice => _mainRefused && HasReserve ? options.AzureVoiceReserva.Trim() : options.AzureVoice.Trim();

    private bool HasReserve => !string.IsNullOrWhiteSpace(options.AzureVoiceReserva) &&
        !string.Equals(options.AzureVoiceReserva.Trim(), options.AzureVoice.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Formato da fala pro app (WAV, toca direto no Godot).</summary>
    public const string WavFormat = "riff-24khz-16bit-mono-pcm";

    /// <summary>Formato que a Echo aceita no &lt;audio&gt; da Alexa: MP3 de 48 kbps a 24 kHz.</summary>
    public const string Mp3Format = "audio-24khz-48kbitrate-mono-mp3";

    public Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct) => SynthesizeAsync(text, WavFormat, ct);

    /// <summary>A mesma voz (Thalita, tom, pausas, reserva) no formato pedido.</summary>
    public async Task<byte[]?> SynthesizeAsync(string text, string format, CancellationToken ct)
    {
        if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
        var clean = PiperTextToSpeech.Clean(text);
        var voice = Voice;
        var (wav, status) = await RequestAsync(clean, voice, format, ct);
        if (wav is null && status == 400 && _pauses && !IsHd(voice))
        {
            // Recusou o SSML: pode ser o ajuste de pausas. Tira e tenta de novo (e não insiste nele).
            _pauses = false;
            logger.LogWarning("Azure recusou o SSML com pausas curtas; seguindo sem elas");
            (wav, status) = await RequestAsync(clean, voice, format, ct);
        }
        if (wav is not null || !HasReserve || voice != options.AzureVoice.Trim()) return wav;
        // A principal falhou: tenta a reserva nesta mesma frase (o dono não fica sem a Thalita).
        if (status is 400 or 404)
        {
            _mainRefused = true;
            logger.LogWarning("Voz {Voice} recusada pela Azure ({Status}); usando a reserva {Reserve}",
                voice, status, options.AzureVoiceReserva.Trim());
        }
        return (await RequestAsync(clean, options.AzureVoiceReserva.Trim(), format, ct)).Wav;
    }

    private async Task<(byte[]? Wav, int Status)> RequestAsync(string text, string voice, string format, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Url)
            {
                Content = new StringContent(Ssml(text, options, voice, _pauses), Encoding.UTF8, "application/ssml+xml"),
            };
            // A chave vai no cabeçalho (e não na URL) pra não aparecer em log de requisição.
            request.Headers.Add("Ocp-Apim-Subscription-Key", options.AzureKey.Trim());
            request.Headers.Add("X-Microsoft-OutputFormat", format);
            request.Headers.Add("User-Agent", "pimpolho-core");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Voz da Azure ({Voice}) falhou: {Status}", voice, (int)response.StatusCode);
                return (null, (int)response.StatusCode);
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (format != WavFormat) return (bytes.Length > 0 ? bytes : null, 200);
            return (Wav.IsWav(bytes) ? bytes : bytes.Length > 0 ? Wav.FromPcm16(bytes, 24000) : null, 200);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.LogWarning("Voz da Azure ({Voice}) falhou: {Error}", voice, ex.Message);
            return (null, 0);
        }
    }

    /// <summary>
    /// O pedido em SSML: voz, tom e velocidade. As vozes "Multilingual" adivinham a língua
    /// pelo texto; o &lt;lang&gt; garante português (senão uma frase curta pode sair em inglês).
    /// A voz HD vai sem tom nem velocidade: ela tira a entonação do próprio texto (e não
    /// aceita todo SSML), então mexer nisso só deixaria a fala travada.
    /// </summary>
    public static string Ssml(string text, SpeechOptions options, string? voice = null, bool pauses = true)
    {
        voice ??= options.AzureVoice.Trim();
        var body = SecurityElement.Escape(text);
        var head = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' " +
                   "xmlns:mstts='https://www.w3.org/2001/mstts' xml:lang='pt-BR'>" +
                   $"<voice name='{SecurityElement.Escape(voice)}'>";
        if (IsHd(voice)) return head + body + "</voice></speak>";
        // Pausas mais curtas: na vírgula e nas pontas de cada pedaço (senão a fala sai picotada).
        if (pauses)
            head += Silence("Comma-exact", options.AzurePausaVirgula) +
                Silence("Leading-exact", options.AzurePausaPontas) +
                Silence("Tailing-exact", options.AzurePausaPontas);
        if (voice.Contains("Multilingual", StringComparison.OrdinalIgnoreCase))
            body = $"<lang xml:lang='pt-BR'>{body}</lang>";
        return head +
               $"<prosody pitch='{SecurityElement.Escape(options.AzurePitch)}' rate='{SecurityElement.Escape(options.AzureRate)}'>" +
               body + "</prosody></voice></speak>";
    }

    private static string Silence(string type, string value) =>
        string.IsNullOrWhiteSpace(value) ? "" : $"<mstts:silence type='{type}' value='{SecurityElement.Escape(value.Trim())}'/>";

    public static bool IsHd(string voice) => voice.Contains(":DragonHD", StringComparison.OrdinalIgnoreCase);
}
