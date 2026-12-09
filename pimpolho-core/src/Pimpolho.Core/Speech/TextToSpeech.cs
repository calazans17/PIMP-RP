using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Pimpolho.Core.Agent;

namespace Pimpolho.Core.Speech;

/// <summary>Texto -> áudio WAV pra voz do Pimpolho.</summary>
public interface ITextToSpeech
{
    bool Ready { get; }
    /// <summary>WAV (PCM 16 bits mono), ou null se não deu (aí fica só o balão).</summary>
    Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct);
}

/// <summary>
/// Piper (programa de voz livre que roda na CPU, sem internet), com uma voz em
/// português do Brasil. Vem na imagem Docker em /opt/piper; no PC, sem ele, fica desligado.
///
/// Fica ABERTO entre uma fala e outra (--json-input: uma linha por fala), pra não
/// carregar o modelo de voz toda vez, que é o que mais demora. Se o modo aberto
/// falhar, cai pro jeito simples (abre o Piper por fala).
/// </summary>
public sealed class PiperTextToSpeech(SpeechOptions options, ICommandRunner runner, ILogger<PiperTextToSpeech> logger)
    : ITextToSpeech, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Process? _process;
    private int _persistentFailures;

    // Piper ou Kokoro: os dois falam o mesmo protocolo (--json-input / --output_file).
    private readonly string _command = options.UsesKokoro ? options.KokoroCommand : options.VoiceCommand;
    private readonly string _model = options.UsesKokoro ? options.KokoroModel : options.VoiceModel;
    private readonly double _tone = options.UsesKokoro ? options.KokoroTone : options.VoiceTone;

    public bool Ready => options.Voice && File.Exists(_model)
        && (File.Exists(_command) || !_command.Contains('/'))
        && (!options.UsesKokoro || File.Exists(options.KokoroScript));

    /// <summary>Qual motor está valendo (aparece no /health).</summary>
    public string Engine => options.UsesKokoro ? "kokoro" : "piper";

    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
        var clean = Clean(text);
        if (_persistentFailures < 2)
        {
            var wav = await PersistentAsync(clean, ct);
            if (wav is not null) return wav;
        }
        return await OneShotAsync(clean, ct);
    }

    /// <summary>Uma linha só, sem quebras (cada linha vira uma fala no Piper).</summary>
    public static string Clean(string text) => string.Join(' ', text.Split((char[])['\r', '\n'],
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private string[] BaseArgs() => options.UsesKokoro
        ? [options.KokoroScript, "--model", options.KokoroModel, "--voices", options.KokoroVoices,
           "--voice", options.KokoroVoice, "--speed", options.KokoroSpeed.ToString(CultureInfo.InvariantCulture),
            "--robo", options.KokoroRobo.ToString(CultureInfo.InvariantCulture)]
        : ["--model", options.VoiceModel,
           "--length_scale", options.VoiceLengthScale.ToString(CultureInfo.InvariantCulture)];

    private async Task<byte[]?> PersistentAsync(string text, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        var file = TempFile();
        try
        {
            var process = EnsureProcess();
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { text, output_file = file }));
            await process.StandardInput.FlushAsync(ct);

            // O Piper escreve o caminho do arquivo quando termina a fala.
            var read = process.StandardOutput.ReadLineAsync(ct).AsTask();
            if (await Task.WhenAny(read, Task.Delay(Timeout, ct)) != read || string.IsNullOrEmpty(await read) || !File.Exists(file))
                throw new IOException("o Piper aberto não devolveu a fala a tempo");
            _persistentFailures = 0;
            return Wav.Retime(await File.ReadAllBytesAsync(file, ct), _tone);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _persistentFailures++;
            logger.LogWarning("Piper aberto falhou ({Error}); usando o modo simples", ex.Message);
            KillProcess();
            return null;
        }
        finally
        {
            TryDelete(file);
            _lock.Release();
        }
    }

    private Process EnsureProcess()
    {
        if (_process is { HasExited: false }) return _process;
        KillProcess();
        var psi = new ProcessStartInfo(_command)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var a in BaseArgs()) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--json-input");
        _process = Process.Start(psi) ?? throw new IOException("não consegui abrir o Piper");
        _process.ErrorDataReceived += (_, _) => { };  // o Piper fala bastante no stderr; só descarta
        _process.BeginErrorReadLine();
        return _process;
    }

    private async Task<byte[]?> OneShotAsync(string text, CancellationToken ct)
    {
        var file = TempFile();
        try
        {
            var result = await runner.RunAsync(_command, [.. BaseArgs(), "--output_file", file],
                Path.GetTempPath(), text, Timeout, ct);
            if (!result.Ok || !File.Exists(file))
            {
                logger.LogWarning("Piper falhou: {Error}", result.Describe());
                return null;
            }
            return Wav.Retime(await File.ReadAllBytesAsync(file, ct), _tone);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Piper falhou");
            return null;
        }
        finally
        {
            TryDelete(file);
        }
    }

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"pimpolho-voz-{Guid.NewGuid():N}.wav");

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void KillProcess()
    {
        try { if (_process is { HasExited: false }) _process.Kill(true); } catch (Exception) { }
        _process?.Dispose();
        _process = null;
    }

    public void Dispose() => KillProcess();
}

/// <summary>
/// Corta a fala em pedaços pra voz começar logo: a 1ª frase sai sozinha (o app já toca
/// enquanto o resto é gerado) e as outras vão juntas em pedaços de até ~180 letras.
/// Pedaço curto também não estoura o tempo do Piper numa máquina fraca.
/// </summary>
public static class VoiceChunks
{
    private const int MaxChunk = 180;
    private const int ShortSentence = 40;

    public static List<string> Split(string text)
    {
        var sentences = System.Text.RegularExpressions.Regex
            .Split(PiperTextToSpeech.Clean(text), @"(?<=[.!?…;])\s+")
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var chunks = new List<string>();
        foreach (var sentence in sentences)
        {
            // Uma frase por pedaço (o próximo fica pronto enquanto o atual toca, sem buraco
            // no meio da fala); só frase curtinha gruda na seguinte.
            if (chunks.Count > 1 && chunks[^1].Length < ShortSentence && chunks[^1].Length + 1 + sentence.Length <= MaxChunk)
                chunks[^1] += " " + sentence;
            else
                chunks.Add(sentence);
        }
        return chunks;
    }
}

/// <summary>
/// Risada escrita ("haha", "hehe", "kkk", "rsrs"): a voz lê isso seco ("rá rá") ou soletra,
/// então ela sai do texto da voz e o app toca uma risadinha de robô no lugar (risada=true).
/// O balão continua com o texto original.
/// </summary>
public static class Laugh
{
    private static readonly System.Text.RegularExpressions.Regex Pattern = new(
        @"\b(?:h[aeiu]){2,}h?\b|\b(?:rs){2,}\b|\bk{3,}\b[,.!]*\s*",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool Has(string text) => Pattern.IsMatch(text);

    /// <summary>O texto sem a risada (e sem a vírgula/espaço que sobrar dela).</summary>
    public static string Strip(string text)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(Pattern.Replace(text, ""), @"^[\s,.!]+", "");
        clean = System.Text.RegularExpressions.Regex.Replace(clean, @"\s*,\s*([.!?])", "$1");
        clean = System.Text.RegularExpressions.Regex.Replace(clean, @"\s+([,.!?])", "$1");
        clean = System.Text.RegularExpressions.Regex.Replace(clean, @"\s{2,}", " ").Trim();
        // Começo de fala com letra maiúscula (a voz entona melhor como começo de frase).
        return clean.Length > 0 ? char.ToUpper(clean[0]) + clean[1..] : clean;
    }
}
