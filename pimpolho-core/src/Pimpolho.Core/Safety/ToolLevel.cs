namespace Pimpolho.Core.Safety;

/// <summary>
/// Níveis de segurança do dossiê (seção de segurança): VERDE executa direto,
/// AMARELO só com confirmação na tela, VERMELHO nunca por voz/chat.
/// O nível é do CÓDIGO (catálogo de ferramentas), nunca do prompt:
/// "o prompt pede, o portão garante".
/// </summary>
public enum ToolLevel
{
    Verde,
    Amarelo,
    Vermelho,
}
