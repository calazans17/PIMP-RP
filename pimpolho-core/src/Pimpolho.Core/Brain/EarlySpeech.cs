using System.Text;
using System.Text.Json;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Junta os pedaços do JSON da resposta enquanto o Claude Code escreve e, quando o texto de
/// "fala" fecha, manda falar na hora. A fala é o primeiro campo do esquema, então ela fica
/// pronta bem antes do resto (emoção, ação, lembrar...), e a voz começa mais cedo.
/// </summary>
public sealed class EarlySpeech(Func<string, Task> speak, Action? onSpeak = null)
{
    private readonly StringBuilder _json = new();
    private readonly object _gate = new();
    private Task _speaking = Task.CompletedTask;

    /// <summary>Já mandou a fala (o Apply não repete).</summary>
    public bool Spoken { get; private set; }

    public void Feed(string part)
    {
        string? fala;
        lock (_gate)
        {
            if (Spoken) return;
            _json.Append(part);
            fala = FindFala(_json.ToString());
            if (fala is null || fala.Trim().Length == 0) return;
            Spoken = true;
        }
        onSpeak?.Invoke();
        _speaking = speak(fala.Trim());
    }

    /// <summary>Espera a fala adiantada terminar de sair, antes das outras ações do turno.</summary>
    public async Task WaitAsync()
    {
        try { await _speaking; }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    /// <summary>O valor de "fala" no JSON parcial, só quando a string já fechou; senão null.</summary>
    public static string? FindFala(string json)
    {
        var key = json.IndexOf("\"fala\"", StringComparison.Ordinal);
        if (key < 0) return null;
        var i = key + 6;
        while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
        if (i >= json.Length || json[i] != ':') return null;
        i++;
        while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
        if (i >= json.Length || json[i] != '"') return null;
        var start = i;
        for (i++; i < json.Length; i++)
        {
            if (json[i] == '\\') { i++; continue; }
            if (json[i] != '"') continue;
            try { return JsonSerializer.Deserialize<string>(json[start..(i + 1)]); }
            catch (JsonException) { return null; }
        }
        return null;
    }
}
