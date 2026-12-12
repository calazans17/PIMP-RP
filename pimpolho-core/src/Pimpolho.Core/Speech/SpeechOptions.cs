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

    /// <summary>
    /// Ouvir com a Azure (com AZURE_SPEECH_KEY): entende bem melhor voz de longe. O Whisper
    /// fica de reserva. Speech__AzureEscuta=false volta a ouvir só com o Whisper.
    /// </summary>
    public bool AzureEscuta { get; set; } = true;

    /// <summary>Onde o modelo fica salvo (baixado uma vez). Vazio = {DataDir}/modelos.</summary>
    public string ModelDir { get; set; } = "";

    public int MaxSeconds { get; set; } = 30;

    /// <summary>
    /// Modo rápido do Whisper: a "janela" do modelo fica do tamanho do trecho (o padrão
    /// processa sempre 30 s, mesmo pra um "Pimpolho, que horas são?" de 2 s) e sem
    /// tentar de novo com outra temperatura. Se entender pior, Speech__Fast=false.
    /// </summary>
    public bool Fast { get; set; } = true;

    /// <summary>Voz do Pimpolho gerada no servidor (Piper). Sem o Piper instalado, o app usa a voz do celular.</summary>
    public bool Voice { get; set; } = true;
    public string VoiceCommand { get; set; } = "/opt/piper/piper";
    public string VoiceModel { get; set; } = "/opt/piper/voz.onnx";
    /// <summary>Menor = fala mais rápido (1.0 é o normal do modelo). O tom (VoiceTone) já acelera um pouco.</summary>
    public double VoiceLengthScale { get; set; } = 1.0;
    /// <summary>Tom do Pimpolho na voz do Piper: toca 10% mais rápido e agudo (sem efeito, sem distorção).</summary>
    public double VoiceTone { get; set; } = 1.1;

    /// <summary>
    /// Motor da voz local: "piper" (leve, cabe no servidor grátis) ou "kokoro" (mais natural e
    /// fofinha, pede uns 400 MB a mais; usado no PC de casa, ver deploy/casa/docker-compose.yml).
    /// </summary>
    public string Engine { get; set; } = "piper";
    public string KokoroCommand { get; set; } = "/opt/kokoro/venv/bin/python";
    public string KokoroScript { get; set; } = "/opt/kokoro/kokoro_servidor.py";
    public string KokoroModel { get; set; } = "/opt/kokoro/kokoro.onnx";
    public string KokoroVoices { get; set; } = "/opt/kokoro/voices.bin";
    /// <summary>pf_dora (feminina), pm_alex ou pm_santa (masculinas).</summary>
    public string KokoroVoice { get; set; } = "pf_dora";
    /// <summary>Velocidade no Kokoro; o andamento final é KokoroSpeed x KokoroTone (0,8 x 1,22 ≈ 0,98).</summary>
    public double KokoroSpeed { get; set; } = 0.8;
    /// <summary>Tom do Pimpolho no Kokoro (1,22 ≈ 3,5 semitons mais agudo: vozinha de bichinho, sem distorcer).</summary>
    public double KokoroTone { get; set; } = 1.22;
    /// <summary>
    /// Metálico de robô (0 = voz natural, 1 = bem robô), feito no kokoro_servidor.py. Desligado:
    /// o dono preferiu a voz natural; o "pique robozinho" fica nos bipes do app.
    /// </summary>
    public double KokoroRobo { get; set; } = 0;

    public bool UsesKokoro => string.Equals(Engine, "kokoro", StringComparison.OrdinalIgnoreCase);

    /// <summary>Chave da voz do Google (Chirp 3 HD). Vazia = só o Piper. Vem de GOOGLE_TTS_KEY.</summary>
    public string GoogleKey { get; set; } = "";
    /// <summary>Qual voz do Google. Ouça as opções na página do Chirp 3 HD e troque por Speech__GoogleVoice.</summary>
    public string GoogleVoice { get; set; } = "pt-BR-Chirp3-HD-Puck";
    public double GoogleSpeakingRate { get; set; } = 1.05;

    /// <summary>Chave da voz da Azure (Speech, plano Free F0). Vazia = desligada. Vem de AZURE_SPEECH_KEY.</summary>
    public string AzureKey { get; set; } = "";
    /// <summary>Região do recurso Speech (a mesma do portal). Vem de AZURE_SPEECH_REGION.</summary>
    public string AzureRegion { get; set; } = "brazilsouth";
    /// <summary>
    /// Voz da Azure. Troque por Speech__AzureVoice (ex: pt-BR-FranciscaNeural, ou a HD
    /// pt-BR-Thalita:DragonHDLatestNeural, que põe emoção sozinha mas o dono achou pior em 09/12).
    /// </summary>
    public string AzureVoice { get; set; } = "pt-BR-ThalitaMultilingualNeural";
    /// <summary>
    /// Voz de reserva quando a principal é recusada (a HD não existe em toda região/plano).
    /// Vazia = sem reserva. Troque por Speech__AzureVoiceReserva.
    /// </summary>
    public string AzureVoiceReserva { get; set; } = "pt-BR-ThalitaNeural";
    /// <summary>Tom (ex: +8%, +15%, 0%). Mais agudo = mais "bichinho", sem distorcer: a Azure já gera assim. A voz HD ignora (ela decide a entonação).</summary>
    public string AzurePitch { get; set; } = "+8%";
    /// <summary>Velocidade (ex: 0%, +10%, -5%).</summary>
    public string AzureRate { get; set; } = "+0%";
    /// <summary>
    /// Pausa na vírgula (a padrão da Azure é longa e deixa a fala travada). Vazia = a da Azure.
    /// Troque por Speech__AzurePausaVirgula (ex: 50ms, 150ms).
    /// </summary>
    public string AzurePausaVirgula { get; set; } = "90ms";
    /// <summary>
    /// Silêncio no começo e no fim de cada pedaço de áudio: a fala vem em pedaços (uma frase
    /// por vez) e o silêncio de sobra de um mais o do outro virava um buraco entre as frases.
    /// </summary>
    public string AzurePausaPontas { get; set; } = "40ms";
}
