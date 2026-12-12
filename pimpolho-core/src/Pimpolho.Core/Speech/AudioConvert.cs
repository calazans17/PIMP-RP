namespace Pimpolho.Core.Speech;

/// <summary>Converte o áudio que vem do Godot (PCM 16 bits) no formato do Whisper: mono, 16 kHz, float.</summary>
public static class AudioConvert
{
    public const int WhisperRate = 16000;

    public static float[] Pcm16ToWhisper(byte[] pcm, int sampleRate, int channels)
    {
        if (sampleRate <= 0 || channels is < 1 or > 2)
            throw new ArgumentException("Formato de áudio inválido.");

        var frames = pcm.Length / (2 * channels);
        var mono = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var sum = 0f;
            for (var c = 0; c < channels; c++)
                sum += BitConverter.ToInt16(pcm, (i * channels + c) * 2) / 32768f;
            mono[i] = sum / channels;
        }

        if (sampleRate == WhisperRate) return mono;

        // Reamostragem linear: suficiente pra fala.
        var outLength = (int)((long)frames * WhisperRate / sampleRate);
        var output = new float[outLength];
        var step = (double)sampleRate / WhisperRate;
        for (var i = 0; i < outLength; i++)
        {
            var pos = i * step;
            var idx = (int)pos;
            var frac = (float)(pos - idx);
            var a = mono[Math.Min(idx, frames - 1)];
            var b = mono[Math.Min(idx + 1, frames - 1)];
            output[i] = a + (b - a) * frac;
        }
        return output;
    }

    /// <summary>Volta pro PCM 16 bits (o que a Azure recebe no WAV).</summary>
    public static byte[] ToPcm16(float[] samples)
    {
        var pcm = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(Math.Clamp(samples[i], -1f, 1f) * 32767f));
        return pcm;
    }

    /// <summary>
    /// Voz de longe chega baixinha: sobe o volume até o pico ficar em ~90% (no máximo 8x,
    /// pra não transformar chiado em "fala"). Áudio que já está alto fica como está.
    /// </summary>
    public static float[] Normalize(float[] samples, float target = 0.9f, float maxGain = 8f)
    {
        var peak = 0f;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        if (peak <= 0.0005f || peak >= target) return samples;
        var gain = Math.Min(target / peak, maxGain);
        var output = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) output[i] = samples[i] * gain;
        return output;
    }
}
