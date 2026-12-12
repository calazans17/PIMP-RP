using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Escuta em tempo real: o app manda o áudio em pedaços enquanto a pessoa fala e o texto
/// vai saindo junto (pra legenda na tela). Quando ela para, a transcrição já está pronta:
/// não tem mais a espera de mandar o trecho inteiro e só então transcrever.
/// </summary>
public interface IStreamingSpeechToText
{
    bool Ready { get; }

    /// <summary>Abre um reconhecimento; <paramref name="onPartial"/> recebe o texto até agora.</summary>
    IStreamingRecognition Start(Action<string> onPartial);
}

public interface IStreamingRecognition : IDisposable
{
    /// <summary>Mais um pedaço: PCM 16 bits, mono, 16 kHz.</summary>
    void Push(byte[] pcm16k);

    /// <summary>A pessoa parou de falar: devolve o texto final (falha = exceção, quem chama usa a reserva).</summary>
    Task<string> FinishAsync(CancellationToken ct);
}

/// <summary>
/// Reconhecimento contínuo da Azure (Speech SDK), com "Pimpolho" na lista de frases: a
/// Azure passa a esperar esse nome e para de escrever "Pim Polho", "pimpolio"...
/// </summary>
public sealed class AzureStreamingSpeechToText(SpeechOptions options, ILogger<AzureStreamingSpeechToText> logger)
    : IStreamingSpeechToText
{
    /// <summary>A biblioteca nativa não carregou (máquina sem as dependências): não tenta mais.</summary>
    private volatile bool _broken;

    public bool Ready => !_broken && options.AzureEscuta && !string.IsNullOrWhiteSpace(options.AzureKey)
        && !string.IsNullOrWhiteSpace(options.AzureRegion);

    public IStreamingRecognition Start(Action<string> onPartial)
    {
        try
        {
            return new Recognition(options, onPartial, logger);
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or BadImageFormatException)
        {
            _broken = true;
            logger.LogWarning("Escuta em tempo real indisponível ({Error}); vai pelo jeito antigo", ex.Message);
            throw;
        }
    }

    private sealed class Recognition : IStreamingRecognition
    {
        private readonly PushAudioInputStream _stream;
        private readonly AudioConfig _audio;
        private readonly SpeechRecognizer _recognizer;
        private readonly Task _started;
        private readonly List<string> _finals = [];
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private string? _error;

        public Recognition(SpeechOptions options, Action<string> onPartial, ILogger logger)
        {
            var config = SpeechConfig.FromSubscription(options.AzureKey.Trim(), options.AzureRegion.Trim());
            config.SpeechRecognitionLanguage = options.Language.Trim().ToLowerInvariant() is "pt" or "" ? "pt-BR" : options.Language.Trim();
            config.SetProfanity(ProfanityOption.Raw);
            _stream = AudioInputStream.CreatePushStream(AudioStreamFormat.GetWaveFormatPCM(16000, 16, 1));
            _audio = AudioConfig.FromStreamInput(_stream);
            _recognizer = new SpeechRecognizer(config, _audio);
            PhraseListGrammar.FromRecognizer(_recognizer).AddPhrase("Pimpolho");
            _recognizer.Recognizing += (_, e) => onPartial(Join(e.Result.Text));
            _recognizer.Recognized += (_, e) =>
            {
                if (e.Result.Reason != ResultReason.RecognizedSpeech || string.IsNullOrWhiteSpace(e.Result.Text)) return;
                lock (_finals) _finals.Add(e.Result.Text.Trim());
                onPartial(Join(""));
            };
            _recognizer.Canceled += (_, e) =>
            {
                if (e.Reason == CancellationReason.Error)
                {
                    _error = $"{e.ErrorCode}: {e.ErrorDetails}";
                    logger.LogWarning("Escuta em tempo real cancelada ({Error})", _error);
                }
                _stopped.TrySetResult();
            };
            _recognizer.SessionStopped += (_, _) => _stopped.TrySetResult();
            _started = _recognizer.StartContinuousRecognitionAsync();
        }

        private string Join(string partial)
        {
            lock (_finals)
                return string.Join(" ", _finals.Append(partial.Trim()).Where(t => t.Length > 0));
        }

        public void Push(byte[] pcm16k) => _stream.Write(pcm16k);

        public async Task<string> FinishAsync(CancellationToken ct)
        {
            await _started.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _stream.Close();  // fim do áudio: a Azure fecha a última frase e encerra a sessão
            await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(6), ct);
            await _recognizer.StopContinuousRecognitionAsync();
            if (_error is not null) throw new InvalidOperationException("Escuta em tempo real falhou: " + _error);
            return Join("");
        }

        public void Dispose()
        {
            _recognizer.Dispose();
            _audio.Dispose();
            _stream.Dispose();
        }
    }
}
