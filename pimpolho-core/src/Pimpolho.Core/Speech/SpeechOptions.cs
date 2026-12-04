namespace Pimpolho.Core.Speech;

/// <summary>
/// Voz -> texto (seção "Speech" do appsettings.json). Roda o Whisper LOCAL no
/// PC (whisper.cpp via Whisper.net): grátis, sem mandar sua voz pra fora.
/// </summary>
public sealed class SpeechOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>tiny | base | small | medium. base é rápido; small entende melhor português e pede ~500 MB.</summary>
    public string Model { get; set; } = "base";

    public string Language { get; set; } = "pt";

    /// <summary>Onde o modelo fica salvo (baixado uma vez). Vazio = {DataDir}/modelos.</summary>
    public string ModelDir { get; set; } = "";

    public int MaxSeconds { get; set; } = 30;
}
