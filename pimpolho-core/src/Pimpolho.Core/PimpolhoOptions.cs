namespace Pimpolho.Core;

/// <summary>
/// Configuração do Core (seção "Pimpolho" do appsettings.json, ou variáveis de
/// ambiente PIMPOLHO__CAMPO — ex: PIMPOLHO__DAILYBUDGETUSD=2).
/// </summary>
public sealed class PimpolhoOptions
{
    /// <summary>
    /// "auto", "claude" (API paga), "assinatura" (Claude Code com a sua assinatura Pro/Max) ou "offline".
    /// auto: API se houver chave; senão assinatura se houver CLAUDE_CODE_OAUTH_TOKEN; senão offline.
    /// </summary>
    public string Brain { get; set; } = "auto";

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>low | medium | high | xhigh | max. Conversa curta: low responde mais rápido e gasta menos.</summary>
    public string Effort { get; set; } = "low";

    /// <summary>Quantas idas e voltas de ferramenta o cérebro pode dar por mensagem.</summary>
    public int MaxToolRounds { get; set; } = 6;

    /// <summary>Ao passar disso, a conversa recomeça do zero (memória de longo prazo é a 0.6).</summary>
    public int MaxHistoryMessages { get; set; } = 60;

    /// <summary>Teto de gasto da API por dia, em dólares. 0 = sem cérebro Claude.</summary>
    public decimal DailyBudgetUsd { get; set; } = 1.0m;

    public int ConfirmTimeoutSeconds { get; set; } = 30;

    /// <summary>Se preenchido, o Godot precisa mandar esse token no "hello".</summary>
    public string Token { get; set; } = "";

    /// <summary>Pasta onde ficam gasto diário e fila de projetos.</summary>
    public string DataDir { get; set; } = "data";

    /// <summary>Modo assinatura: o programa do Claude Code.</summary>
    public string ClaudeCommand { get; set; } = "claude";

    /// <summary>Modo assinatura: modelo (opus, sonnet, haiku ou nome completo). Vazio = padrão do seu plano.</summary>
    public string SubscriptionModel { get; set; } = "sonnet";

    /// <summary>Tempo máximo de uma resposta (pesquisa na web pode levar uns segundos a mais).</summary>
    public int SubscriptionTimeoutSeconds { get; set; } = 120;

    /// <summary>Ferramentas do Claude Code na conversa. Vazio = nenhuma (só conversa).</summary>
    public string SubscriptionTools { get; set; } = "WebSearch,WebFetch";

    /// <summary>Depois de tantas mensagens a conversa recomeça (a memória de longo prazo fica).</summary>
    public int SubscriptionMaxTurns { get; set; } = 80;

    /// <summary>Fecha o Claude Code depois desse tempo parado (volta sozinho na próxima mensagem).</summary>
    public int SubscriptionIdleMinutes { get; set; } = 20;

    /// <summary>Fuso do dono, pra data e hora que o Pimpolho vê.</summary>
    public string TimeZone { get; set; } = "America/Sao_Paulo";

    /// <summary>
    /// Pensamento estendido no papo. Desligado = responde bem mais rápido (conversa não precisa
    /// "pensar"); as rotinas e o agente de código continuam pensando à vontade.
    /// </summary>
    public bool SubscriptionThinking { get; set; } = false;

    /// <summary>
    /// E-mail pelo conector do Gmail do claude.ai. Precisa do Claude Code logado com /login no
    /// servidor (o token do setup-token não carrega conectores). Liga com Pimpolho__Email=true.
    /// </summary>
    public bool Email { get; set; } = false;

    /// <summary>Ferramentas do conector que a conversa pode usar sozinha (ler e rascunhar). Confira os nomes com /mcp.</summary>
    public string EmailReadTools { get; set; } =
        "mcp__claude_ai_Gmail__search_threads,mcp__claude_ai_Gmail__get_thread,mcp__claude_ai_Gmail__get_message," +
        "mcp__claude_ai_Gmail__list_labels,mcp__claude_ai_Gmail__list_drafts,mcp__claude_ai_Gmail__create_draft";

    /// <summary>A ferramenta de envio: a conversa nunca tem; só o envio confirmado na tela.</summary>
    public string EmailSendTool { get; set; } = "mcp__claude_ai_Gmail__send_message";
}
