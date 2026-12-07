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

    /// <summary>Voz do Pimpolho gerada no servidor (Piper). Sem o Piper instalado, o app usa a voz do celular.</summary>
    public bool Voice { get; set; } = true;
    public string VoiceCommand { get; set; } = "/opt/piper/piper";
    public string VoiceModel { get; set; } = "/opt/piper/voz.onnx";
    /// <summary>Menor = fala mais rápido (1.0 é o normal do modelo). O tom (VoiceTone) já acelera um pouco.</summary>
    public double VoiceLengthScale { get; set; } = 1.0;
    /// <summary>Tom do Pimpolho na voz do Piper: toca 10% mais rápido e agudo (sem efeito, sem distorção).</summary>
    public double VoiceTone { get; set; } = 1.1;

    /// <summary>Chave da voz do Google (Chirp 3 HD). Vazia = só o Piper. Vem de GOOGLE_TTS_KEY.</summary>
    public string GoogleKey { get; set; } = "";
    /// <summary>Qual voz do Google. Ouça as opções na página do Chirp 3 HD e troque por Speech__GoogleVoice.</summary>
    public string GoogleVoice { get; set; } = "pt-BR-Chirp3-HD-Puck";
    public double GoogleSpeakingRate { get; set; } = 1.05;
}
