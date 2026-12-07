using System.Globalization;
using System.Text;

namespace Pimpolho.Core.Speech;

/// <summary>
/// Modo ouvinte: o app manda cada trecho de fala que ouvir; só vira conversa se
/// tiver o nome "Pimpolho". O Whisper escreve o nome de vários jeitos
/// ("Pim polho", "Pimpoio", "Pinpolho"...), então a comparação é aproximada.
/// </summary>
public static class WakeWord
{
    private const string Name = "pimpolho";

    /// <summary>Frases que o Whisper "inventa" em barulho/silêncio.</summary>
    private static readonly string[] Hallucinations =
        ["legendas pela comunidade", "amara.org", "obrigado por assistir", "inscreva-se", "legenda", "tchau tchau"];

    public static bool Contains(string text)
    {
        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (Close(words[i])) return true;
            if (i + 1 < words.Length && Close(words[i] + words[i + 1])) return true;  // "pim polho"
        }
        return false;
    }

    private static readonly HashSet<string> Greetings =
        ["oi", "ei", "eii", "ey", "they", "o", "e", "ai", "ola", "hey", "opa", "fala", "alo", "psiu", "ow", "oww"];

    /// <summary>
    /// Só chamou ("Pimpolho?", "Ei, Pimpolho!"), sem pedido: dá pra responder na hora,
    /// sem esperar o cérebro, e a pessoa fala o resto em seguida.
    /// </summary>
    public static bool OnlyName(string text)
    {
        var words = Normalize(text).Replace(".", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var named = false;
        for (var i = 0; i < words.Length; i++)
        {
            if (Close(words[i])) { named = true; continue; }
            if (i + 1 < words.Length && Close(words[i] + words[i + 1])) { named = true; i++; continue; }
            if (!Greetings.Contains(words[i])) return false;
        }
        return named;
    }

    /// <summary>Barulho que virou texto: vazio, uma sílaba, ou frase típica de alucinação do Whisper.</summary>
    public static bool IsNoise(string text)
    {
        var n = Normalize(text);
        if (n.Replace(" ", "").Length < 3) return true;
        return Hallucinations.Any(h => n.Contains(Normalize(h), StringComparison.Ordinal));
    }

    private static bool Close(string word) =>
        word.Length is >= 6 and <= 11 && (word.StartsWith("pi") || word.StartsWith("bi"))
        && Distance(word, Name) <= 2;

    public static string Normalize(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) || c == '.' ? c : ' ');
        }
        return sb.ToString();
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
