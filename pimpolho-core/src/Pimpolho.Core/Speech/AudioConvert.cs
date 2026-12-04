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
}
