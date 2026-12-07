using System.Globalization;
using Pimpolho.Core.Agent;

namespace Pimpolho.Core.Speech;

/// <summary>Texto -> áudio WAV pra voz do Pimpolho. O app põe o efeito robótico em cima.</summary>
public interface ITextToSpeech
{
    bool Ready { get; }
    /// <summary>WAV (PCM 16 bits mono), ou null se não deu (aí o app usa a voz do celular).</summary>
    Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct);
}

/// <summary>
/// Piper (programa de voz livre que roda na CPU, sem internet), com uma voz em
/// português do Brasil. Vem na imagem Docker em /opt/piper; no PC, sem ele, fica desligado.
/// </summary>
public sealed class PiperTextToSpeech(SpeechOptions options, ICommandRunner runner, ILogger<PiperTextToSpeech> logger)
    : ITextToSpeech
{
    public bool Ready { get; } = options.Voice && File.Exists(options.VoiceModel)
        && (File.Exists(options.VoiceCommand) || !options.VoiceCommand.Contains('/'));

    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
        var file = Path.Combine(Path.GetTempPath(), $"pimpolho-voz-{Guid.NewGuid():N}.wav");
        try
        {
            var result = await runner.RunAsync(options.VoiceCommand,
                ["--model", options.VoiceModel, "--output_file", file,
                 "--length_scale", options.VoiceLengthScale.ToString(CultureInfo.InvariantCulture)],
                Path.GetTempPath(), text.Trim(), TimeSpan.FromSeconds(20), ct);
            if (!result.Ok || !File.Exists(file))
            {
                logger.LogWarning("Piper falhou: {Error}", result.Describe());
                return null;
            }
            return await File.ReadAllBytesAsync(file, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Piper falhou");
            return null;
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
