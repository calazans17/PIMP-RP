using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Tests;

public class WakeWordTests
{
    [Theory]
    [InlineData("Pimpolho, que horas são?")]
    [InlineData("ô pimpolho tudo bem")]
    [InlineData("Pim polho, vai dormir")]
    [InlineData("Pimpoio, me conta uma piada")]
    [InlineData("pinpolho!")]
    [InlineData("E aí Pimpolhô")]
    public void Acha_o_nome_mesmo_escrito_errado(string text) => Assert.True(WakeWord.Contains(text));

    [Theory]
    [InlineData("vou ali na padaria")]
    [InlineData("pimenta no molho")]
    [InlineData("o polvo")]
    [InlineData("")]
    public void Ignora_fala_sem_o_nome(string text) => Assert.False(WakeWord.Contains(text));

    [Theory]
    [InlineData("")]
    [InlineData("é")]
    [InlineData("Legendas pela comunidade Amara.org")]
    [InlineData("Obrigado por assistir!")]
    public void Barulho(string text) => Assert.True(WakeWord.IsNoise(text));

    [Fact]
    public void Frase_normal_nao_e_barulho() => Assert.False(WakeWord.IsNoise("Pimpolho, acende a luz"));

    [Theory]
    [InlineData("Pimpolho?")]
    [InlineData("Ei, Pimpolho!")]
    [InlineData("Oi Pim polho.")]
    [InlineData("They Pimpolhos.")]  // o Whisper rápido ouviu assim o "Ei, Pimpolho!" no teste do CI
    public void So_chamou_pelo_nome(string text) => Assert.True(WakeWord.OnlyName(text));

    [Theory]
    [InlineData("Pimpolho, que horas são?")]
    [InlineData("oi")]
    [InlineData("")]
    public void Chamou_e_pediu_algo_ou_nem_chamou(string text) => Assert.False(WakeWord.OnlyName(text));

    [Theory]
    [InlineData(2.0, 256)]
    [InlineData(4.0, 256)]
    [InlineData(6.0, 512)]
    [InlineData(14.0, 768)]
    [InlineData(25.0, 1500)]
    public void Janela_do_whisper_do_tamanho_da_fala(double seconds, int context) =>
        Assert.Equal(context, WhisperSpeechToText.AudioContextFor(seconds));
}
