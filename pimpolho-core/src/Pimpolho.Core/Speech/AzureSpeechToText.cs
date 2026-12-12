using System.Net;
using System.Text.Json;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Ouvido da Azure (Speech, a mesma chave da voz da Thalita; plano Free F0: 5 horas de
/// áudio por mês, sem cobrar). Entende português bem melhor que o Whisper "base" da VM,
/// principalmente voz baixa e de longe. Se falhar, quem ouve é o Whisper (ver
/// <see cref="FallbackSpeechToText"/>). A chave vai no cabeçalho, nunca na URL.
/// </summary>
public sealed class AzureSpeechToText(SpeechOptions options, HttpClient http, ILogger<AzureSpeechToText> logger,
    Func<DateTime>? clock = null) : ISpeechToText
{
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);
    private DateTime _pausedUntil = DateTime.MinValue;

    /// <summary>Recusou por cota (429) ou chave (401/403): dá um tempo em vez de errar toda frase.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(30);

    public bool Ready => options.AzureEscuta && !string.IsNullOrWhiteSpace(options.AzureKey)
        && !string.IsNullOrWhiteSpace(options.AzureRegion);

    public bool Paused => _now() < _pausedUntil;

    public string Status => !Ready ? "desligado" : Paused ? "pausado (cota ou chave)" : "pronto";

    /// <summary>"pt" da configuração do Whisper vira "pt-BR", que é o que a Azure entende.</summary>
    public string Language => options.Language.Trim().ToLowerInvariant() is "pt" or "" ? "pt-BR" : options.Language.Trim();

    public string Url =>
        $"https://{options.AzureRegion.Trim()}.stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1" +
        $"?language={Uri.EscapeDataString(Language)}&format=simple&profanity=raw";

    public async Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct)
    {
        if (!Ready) throw new InvalidOperationException("Ouvido da Azure desligado.");
        if (Paused) throw new InvalidOperationException("Ouvido da Azure pausado.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new ByteArrayContent(Wav.FromPcm16(AudioConvert.ToPcm16(samples16kMono), AudioConvert.WhisperRate)),
        };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "audio/wav; codecs=audio/pcm; samplerate=16000");
        request.Headers.Add("Ocp-Apim-Subscription-Key", options.AzureKey.Trim());
        request.Headers.Add("Accept", "application/json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await http.SendAsync(request, timeout.Token);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _pausedUntil = _now() + Pause;
            logger.LogWarning("Ouvido da Azure recusou ({Status}): cota do mês ou chave. Whisper ouve por {Minutes} min",
                (int)response.StatusCode, Pause.TotalMinutes);
        }
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ouvido da Azure falhou: {(int)response.StatusCode}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        var status = json.RootElement.TryGetProperty("RecognitionStatus", out var s) ? s.GetString() : null;
        // NoMatch / InitialSilenceTimeout: era barulho, não fala. Vazio é a resposta certa.
        if (status != "Success") return "";
        return json.RootElement.TryGetProperty("DisplayText", out var text) ? text.GetString()?.Trim() ?? "" : "";
    }
}

/// <summary>
/// Ouve com a Azure e, se ela falhar (sem internet, cota do mês, erro), com o Whisper da VM.
/// O áudio é "levantado" antes (voz de longe chega baixinha): ajuda os dois.
/// </summary>
public sealed class FallbackSpeechToText(ISpeechToText primary, ISpeechToText backup, ILogger<FallbackSpeechToText> logger)
    : ISpeechToText
{
    public ISpeechToText Primary => primary;
    public ISpeechToText Backup => backup;

    public bool Ready => UsePrimary || backup.Ready;

    private bool UsePrimary => primary.Ready && primary is not AzureSpeechToText { Paused: true };

    public string Status => primary.Ready ? $"azure ({primary.Status}); reserva whisper: {backup.Status}" : backup.Status;

    public async Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct)
    {
        var samples = AudioConvert.Normalize(samples16kMono);
        if (UsePrimary)
        {
            try
            {
                return await primary.TranscribeAsync(samples, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning("Ouvido principal falhou ({Error}); usando o Whisper", ex.Message);
            }
        }
        return await backup.TranscribeAsync(samples, ct);
    }
}
