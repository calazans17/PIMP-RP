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
}
