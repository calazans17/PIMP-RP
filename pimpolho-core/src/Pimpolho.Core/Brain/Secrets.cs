using System.Text.RegularExpressions;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Apaga senhas, tokens, chaves e números de cartão do que o dono falou ANTES de ir pro
/// modelo, pra memória ou pra cópia da conversa no celular. Segredo não é assunto do
/// Pimpolho: ele avisa pra trocar e segue a vida.
/// </summary>
public static partial class Secrets
{
    public const string Mark = "[segredo apagado]";

    // Formatos conhecidos de tokens e chaves (Anthropic, GitHub, Google, OpenAI, Slack, AWS).
    [GeneratedRegex(@"\b(?:sk-ant-[A-Za-z0-9_\-]{10,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z_\-]{30,}|sk-[A-Za-z0-9_\-]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AKIA[0-9A-Z]{16})")]
    private static partial Regex Token();

    // "minha senha é X", "a senha do banco é X", "password: X", "pin = 1234" (só o valor).
    [GeneratedRegex(@"(?i)(\b(?:senha|password|pin|token|chave)(?:\s+[^\s:=]+){0,5}?\s*(?:\bé\b|\beh\b|:|=)\s*)(?!(?:a|o|um|uma|muito|mesma|mesmo|igual|fácil|facil|difícil|dificil|forte|fraca|nova|novo|antiga|errada|certa|qual)\b)(\S{4,})")]
    private static partial Regex Labeled();

    // Sequências de 13 a 19 dígitos (com espaço ou traço): cartão, se passar no Luhn.
    [GeneratedRegex(@"\b\d(?:[ \-]?\d){12,18}\b")]
    private static partial Regex Digits();

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var result = Token().Replace(text, Mark);
        result = Labeled().Replace(result, m => m.Groups[2].Value.StartsWith('[') ? m.Value : m.Groups[1].Value + Mark);
        result = Digits().Replace(result, m => Luhn(m.Value) ? Mark : m.Value);
        return result;
    }

    public static bool Contains(string text) => !string.IsNullOrEmpty(text) && Redact(text) != text;

    private static bool Luhn(string value)
    {
        var digits = value.Where(char.IsDigit).Select(c => c - '0').ToArray();
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }
}
