using Pimpolho.Core.Brain;

namespace Pimpolho.Core.Tests;

/// <summary>Senha, token e cartão viram [segredo apagado] antes de ir pro modelo ou pra memória.</summary>
public class SecretsTests
{
    [Theory]
    [InlineData("meu token é sk-ant-oat01-abcdefghijklmnop", "sk-ant")]
    [InlineData("usa esse ghp_abcdefghijklmnopqrstuvwxyz123456", "ghp_")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijk", "github_pat")]
    [InlineData("a chave AIzaSyA1234567890abcdefghijklmnopqrstu", "AIza")]
    [InlineData("minha senha é hunter22", "hunter22")]
    [InlineData("password: Pa$$w0rd!", "Pa$$w0rd")]
    [InlineData("a senha do wifi de casa é minhacasa123", "minhacasa123")]
    [InlineData("cartão 4111 1111 1111 1111 validade 12/30", "4111")]
    public void Apaga_segredos(string text, string secret)
    {
        var clean = Secrets.Redact(text);
        Assert.DoesNotContain(secret, clean);
        Assert.Contains(Secrets.Mark, clean);
        Assert.True(Secrets.Contains(text));
    }

    [Theory]
    [InlineData("me acorda às 7 amanhã")]
    [InlineData("meu telefone é 11 98765-4321")]
    [InlineData("esqueci a senha do wifi, como troca?")]
    [InlineData("a senha é a mesma de sempre? não lembro")]
    [InlineData("a senha é muito difícil de lembrar")]
    [InlineData("o pedido 1234567890123 chegou")]  // 13 dígitos que não são cartão
    public void Nao_apaga_conversa_normal(string text) => Assert.Equal(text, Secrets.Redact(text));
}
