using System.Security;
using System.Text;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Voz da Microsoft (Azure Speech, plano Free F0: 500 mil letras por mês, sem cobrar).
/// A Thalita é natural e fofa; o tom um pouco mais agudo sai da própria Azure (prosody),
/// bem mais limpo que esticar o áudio depois. Só liga com a chave (AZURE_SPEECH_KEY no
/// servidor; nunca no repositório nem na conversa).
/// </summary>
public sealed class AzureTextToSpeech(SpeechOptions options, HttpClient http, ILogger<AzureTextToSpeech> logger)
    : ITextToSpeech
{
    public bool Ready => !string.IsNullOrWhiteSpace(options.AzureKey) && !string.IsNullOrWhiteSpace(options.AzureRegion);

    public string Url => $"https://{options.AzureRegion.Trim()}.tts.speech.microsoft.com/cognitiveservices/v1";

    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Url)
            {
                Content = new StringContent(Ssml(PiperTextToSpeech.Clean(text), options), Encoding.UTF8, "application/ssml+xml"),
            };
            // A chave vai no cabeçalho (e não na URL) pra não aparecer em log de requisição.
            request.Headers.Add("Ocp-Apim-Subscription-Key", options.AzureKey.Trim());
            request.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
            request.Headers.Add("User-Agent", "pimpolho-core");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Voz da Azure falhou: {Status}", (int)response.StatusCode);
                return null;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            return Wav.IsWav(bytes) ? bytes : bytes.Length > 0 ? Wav.FromPcm16(bytes, 24000) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.LogWarning("Voz da Azure falhou: {Error}", ex.Message);
            return null;
        }
    }

    /// <summary>
    /// O pedido em SSML: voz, tom e velocidade. As vozes "Multilingual" adivinham a língua
    /// pelo texto; o &lt;lang&gt; garante português (senão uma frase curta pode sair em inglês).
    /// </summary>
    public static string Ssml(string text, SpeechOptions options)
    {
        var body = SecurityElement.Escape(text);
        if (options.AzureVoice.Contains("Multilingual", StringComparison.OrdinalIgnoreCase))
            body = $"<lang xml:lang='pt-BR'>{body}</lang>";
        return "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='pt-BR'>" +
               $"<voice name='{SecurityElement.Escape(options.AzureVoice)}'>" +
               $"<prosody pitch='{SecurityElement.Escape(options.AzurePitch)}' rate='{SecurityElement.Escape(options.AzureRate)}'>" +
               body + "</prosody></voice></speak>";
    }
}
