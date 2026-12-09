using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Voz do Google Cloud (Chirp 3 HD): natural e com emoção, bem melhor que o Piper.
/// Grátis até 1 milhão de letras por mês (uns milhares de respostas). Só liga com a
/// chave (GOOGLE_TTS_KEY no servidor; nunca no repositório nem na conversa).
/// </summary>
public sealed class GoogleTextToSpeech(SpeechOptions options, HttpClient http, ILogger<GoogleTextToSpeech> logger)
    : ITextToSpeech
{
    private const string Url = "https://texttospeech.googleapis.com/v1/text:synthesize";
    private const int SampleRate = 24000;

    public bool Ready => !string.IsNullOrWhiteSpace(options.GoogleKey);

    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
        var body = new JsonObject
        {
            ["input"] = new JsonObject { ["text"] = PiperTextToSpeech.Clean(text) },
            ["voice"] = new JsonObject { ["languageCode"] = "pt-BR", ["name"] = options.GoogleVoice },
            ["audioConfig"] = new JsonObject
            {
                ["audioEncoding"] = "LINEAR16",
                ["sampleRateHertz"] = SampleRate,
                ["speakingRate"] = options.GoogleSpeakingRate,
            },
        };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(body) };
            // A chave vai no cabeçalho (e não na URL) pra não aparecer em log de requisição.
            request.Headers.Add("X-Goog-Api-Key", options.GoogleKey);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Voz do Google falhou: {Status}", (int)response.StatusCode);
                return null;
            }
            var json = await response.Content.ReadFromJsonAsync<JsonObject>(timeout.Token);
            if (json?["audioContent"]?.GetValue<string>() is not { Length: > 0 } audio) return null;
            var bytes = Convert.FromBase64String(audio);
            return Wav.IsWav(bytes) ? bytes : Wav.FromPcm16(bytes, SampleRate);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException
                                   or System.Text.Json.JsonException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.LogWarning("Voz do Google falhou: {Error}", ex.Message);
            return null;
        }
    }
}

/// <summary>Tenta a voz principal (Azure ou Google); se não der, a reserva (a próxima, até o Piper/Kokoro).</summary>
public sealed class FallbackTextToSpeech(ITextToSpeech primary, ITextToSpeech backup, string primaryName = "google")
    : ITextToSpeech, IDisposable
{
    /// <summary>Qual voz está valendo (aparece no /health).</summary>
    public string Name => primary.Ready ? primaryName : !backup.Ready ? "nenhuma" : backup switch
    {
        FallbackTextToSpeech next => next.Name,
        PiperTextToSpeech local => local.Engine,
        _ => "local",
    };

    public void Dispose()
    {
        (primary as IDisposable)?.Dispose();
        (backup as IDisposable)?.Dispose();
    }

    public bool Ready => primary.Ready || backup.Ready;

    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (primary.Ready && await primary.SynthesizeAsync(text, ct) is { } wav) return wav;
        return backup.Ready ? await backup.SynthesizeAsync(text, ct) : null;
    }
}

/// <summary>Pequenas contas com arquivo WAV (PCM 16 bits).</summary>
public static class Wav
{
    public static bool IsWav(byte[] b) =>
        b.Length >= 44 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F';

    /// <summary>Lê um WAV PCM 16 bits: (amostras, taxa, canais). Usado no --testar-ouvido.</summary>
    public static (byte[] Pcm, int Rate, int Channels) ToPcm16(byte[] wav)
    {
        int rate = 0, channels = 1;
        for (var pos = 12; pos + 8 <= wav.Length;)
        {
            var size = BitConverter.ToInt32(wav, pos + 4);
            var id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, pos + 10);
                rate = BitConverter.ToInt32(wav, pos + 12);
            }
            else if (id == "data")
            {
                return (wav[(pos + 8)..Math.Min(wav.Length, pos + 8 + size)], rate, channels);
            }
            pos += 8 + size + (size & 1);
        }
        return ([], rate, channels);
    }

    public static byte[] FromPcm16(byte[] pcm, int rate, int channels = 1)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels);
        w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length); w.Write(pcm);
        return ms.ToArray();
    }

    /// <summary>
    /// Toca mais rápido (e mais agudo) só mudando a taxa no cabeçalho: sem efeito, sem
    /// distorção. É o "tom de Pimpolho" na voz do Piper, que sozinha soa adulta demais.
    /// </summary>
    public static byte[] Retime(byte[] wav, double factor)
    {
        if (!IsWav(wav) || Math.Abs(factor - 1) < 0.001) return wav;
        var copy = (byte[])wav.Clone();
        for (var pos = 12; pos + 8 <= copy.Length;)
        {
            var size = BitConverter.ToInt32(copy, pos + 4);
            if (copy[pos] == 'f' && copy[pos + 1] == 'm' && copy[pos + 2] == 't' && copy[pos + 3] == ' ')
            {
                var rate = (int)Math.Round(BitConverter.ToInt32(copy, pos + 12) * factor);
                var blockAlign = BitConverter.ToInt16(copy, pos + 20);
                BitConverter.GetBytes(rate).CopyTo(copy, pos + 12);
                BitConverter.GetBytes(rate * blockAlign).CopyTo(copy, pos + 16);
                return copy;
            }
            pos += 8 + size + (size % 2);
        }
        return wav;
    }
}
