namespace Pimpolho.Core;

/// <summary>
/// Configuração do Core (seção "Pimpolho" do appsettings.json, ou variáveis de
/// ambiente PIMPOLHO__CAMPO — ex: PIMPOLHO__DAILYBUDGETUSD=2).
/// </summary>
public sealed class PimpolhoOptions
{
    /// <summary>"auto" (Claude se houver credencial, senão offline), "claude" ou "offline".</summary>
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
}
