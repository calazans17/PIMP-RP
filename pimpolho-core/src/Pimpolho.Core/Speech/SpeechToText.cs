using Whisper.net;
using Whisper.net.Ggml;

namespace Pimpolho.Core.Speech;

public interface ISpeechToText
{
    /// <summary>"pronto", "baixando modelo", "desligado" ou "erro: ...".</summary>
    string Status { get; }

    bool Ready { get; }

    Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct);
}

/// <summary>
/// Whisper local. O modelo (~150 MB no "base") é baixado uma vez na primeira
/// vez que o Core sobe e fica em data/modelos/. Uma transcrição por vez.
/// </summary>
public sealed class WhisperSpeechToText(SpeechOptions options, string modelDir, ILogger<WhisperSpeechToText> logger)
    : ISpeechToText, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private WhisperFactory? _factory;
    private readonly Dictionary<int, WhisperProcessor> _processors = [];
    private volatile string _status = options.Enabled ? "baixando modelo" : "desligado";

    public string Status => _status;

    public bool Ready => _factory is not null;

    public string ModelPath => Path.Combine(modelDir, $"ggml-{options.Model.ToLowerInvariant()}.bin");

    /// <summary>Garante o modelo no disco e carrega. Chamado no começo, em segundo plano.</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        if (!options.Enabled) return;
        try
        {
            if (!File.Exists(ModelPath))
            {
                Directory.CreateDirectory(modelDir);
                logger.LogInformation("Baixando o modelo de voz Whisper '{Model}' (só na primeira vez)...", options.Model);
                var type = options.Model.ToLowerInvariant() switch
                {
                    "tiny" => GgmlType.Tiny,
                    "small" => GgmlType.Small,
                    "medium" => GgmlType.Medium,
                    _ => GgmlType.Base,
                };
                var tmp = ModelPath + ".baixando";
                await using (var model = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(type, QuantizationType.NoQuantization, ct))
                await using (var file = File.Create(tmp))
                {
                    await model.CopyToAsync(file, ct);
                }
                File.Move(tmp, ModelPath, overwrite: true);
            }
            _factory = WhisperFactory.FromPath(ModelPath);
            _status = "pronto";
            logger.LogInformation("Voz pronta: Whisper '{Model}' em {Language}.", options.Model, options.Language);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status = "erro: " + ex.Message;
            logger.LogError(ex, "Voz indisponível: não consegui preparar o Whisper.");
        }
    }

    public async Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct)
    {
        var factory = _factory ?? throw new InvalidOperationException("Voz ainda não está pronta: " + _status);
        var context = options.Fast ? AudioContextFor(samples16kMono.Length / 16000.0) : FullContext;
        await _lock.WaitAsync(ct);
        try
        {
            // Montar o processador aloca memória do modelo: um por tamanho de janela, reaproveitado.
            if (!_processors.TryGetValue(context, out var processor))
            {
                var builder = factory.CreateBuilder()
                    .WithLanguage(options.Language)
                    .WithPrompt("Pimpolho.")  // ajuda o Whisper a escrever o nome dele certo
                    .WithThreads(Math.Max(1, Environment.ProcessorCount - 1));
                if (options.Fast)
                    builder = builder.WithAudioContextSize(context).WithNoContext().WithSingleSegment()
                        .WithTemperatureInc(0f);
                processor = builder.Build();
                _processors[context] = processor;
            }
            var parts = new List<string>();
            await foreach (var segment in processor.ProcessAsync(samples16kMono, ct))
                parts.Add(segment.Text.Trim());
            return Clean(string.Join(" ", parts));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Janela inteira do Whisper (30 s = 1500 posições, 50 por segundo).</summary>
    public const int FullContext = 1500;

    /// <summary>
    /// Janela do tamanho do trecho, com folga de ~1 s e em degraus (cada degrau é um
    /// processador guardado): 2 s de fala usam 256 em vez de 1500, ~6x menos conta.
    /// </summary>
    public static int AudioContextFor(double seconds)
    {
        var needed = (int)Math.Ceiling((seconds + 1.0) * 50);
        foreach (var step in new[] { 256, 512, 768, 1024 })
            if (needed <= step) return step;
        return FullContext;
    }

    /// <summary>Whisper às vezes devolve marcações tipo [música] ou (silêncio) em áudio vazio.</summary>
    public static string Clean(string text)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]|\([^)]*\)", " ");
        return System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    public void Dispose()
    {
        foreach (var processor in _processors.Values) processor.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _factory?.Dispose();
    }
}

/// <summary>Prepara o Whisper em segundo plano pra o Core subir na hora.</summary>
public sealed class SpeechWarmup(ISpeechToText stt) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        (stt is FallbackSpeechToText fallback ? fallback.Backup : stt) is WhisperSpeechToText whisper
            ? whisper.InitializeAsync(stoppingToken)
            : Task.CompletedTask;
}
