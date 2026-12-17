using System.Globalization;
using System.Text;
using Pimpolho.Core.Protocol;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Monta a mensagem do usuário pro modelo: o status do Pimpolho primeiro,
/// depois o que a pessoa disse. Fica na mensagem (não no system prompt) pra
/// não invalidar o cache a cada turno.
/// </summary>
public static class StatusFormatter
{
    public static string Format(BrainTurn turn)
    {
        var sb = new StringBuilder();
        if (turn.Status is { } s)
        {
            sb.Append("<status>");
            Append(sb, "estado", s.State);
            Append(sb, "emocao", s.Emotion);
            Append(sb, "humor", s.Mood);
            Append(sb, "energia", s.Energy);
            Append(sb, "curiosidade", s.Curiosity);
            Append(sb, "social", s.Social);
            Append(sb, "ultima_acao", s.Action);
            Append(sb, "objeto", s.Target);
            if (s.App is > 0) sb.Append(" versao_app=").Append(s.App);
            if (s.Ouvinte is not null) sb.Append(" modo_ouvinte=").Append(s.Ouvinte == true ? "ligado" : "desligado");
            sb.Append("</status>\n");
            if (!string.IsNullOrWhiteSpace(s.Alarmes)) sb.Append("<alarmes>").Append(s.Alarmes.Trim()).Append("</alarmes>\n");
        }
        if (turn.Canal == "alexa")
            sb.Append("<canal>alexa: o dono está falando pela Echo (Alexa), sem tela. Não use painel: tudo que ")
              .Append("importa vai na fala, natural e direto. Se precisar explicar algo, pode usar até quatro frases ")
              .Append("curtas. É a mesma conversa do app. Alarme, timer e lembrete não tocam por aqui (só no celular): ")
              .Append("diga pra ele pedir pelo app ou direto pra Alexa, sem prometer. A conversa só acaba quando o dono se ")
              .Append("despedir: não se despeça antes dele, nem pergunte se ele quer encerrar.</canal>\n");
        // Senha, token ou cartão não chegam ao modelo: vira [segredo apagado].
        sb.Append("<usuario>").Append(Secrets.Redact(turn.Text.Trim())).Append("</usuario>");
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) sb.Append(' ').Append(key).Append('=').Append(value);
    }

    private static void Append(StringBuilder sb, string key, double? value)
    {
        if (value is { } v) sb.Append(' ').Append(key).Append('=').Append(Math.Round(v).ToString(CultureInfo.InvariantCulture));
    }
}
