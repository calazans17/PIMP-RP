using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pimpolho.Core.Brain;

/// <summary>Uma troca da conversa: o que o dono disse e o que o Pimpolho respondeu.</summary>
public sealed record Exchange(DateTime Quando, string Voce, string Pimpolho);

/// <summary>
/// Memória de longo prazo do Pimpolho: fatos curtos sobre o dono ("ele se chama
/// Pedro", "procura vaga de dev .NET"). Fica num JSON no DataDir e entra no
/// prompt toda vez que o cérebro começa, então sobrevive a reinícios e a
/// conversas novas (desde que o disco do servidor seja permanente).
/// </summary>
public sealed class MemoryStore
{
    public const int MaxFacts = 80;
    private const int MaxFactLength = 200;

    /// <summary>Quantas trocas recentes guardar (pra retomar o assunto depois de um reinício).</summary>
    public const int MaxExchanges = 20;
    private const int MaxExchangeText = 400;

    private readonly string _path;
    private readonly string _conversationPath;
    private readonly object _gate = new();
    private List<string> _facts;
    private List<Exchange> _recent;

    public MemoryStore(string path)
    {
        _path = path;
        _conversationPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "conversa-recente.json");
        _facts = Load<List<string>>(path) ?? [];
        _recent = Load<List<Exchange>>(_conversationPath) ?? [];
    }

    /// <summary>Quantas vezes a cópia do app trouxe algo novo (o cérebro reabre pra usar).</summary>
    public int Restores { get; private set; }

    public IReadOnlyList<Exchange> Recent
    {
        get { lock (_gate) return _recent.ToList(); }
    }

    /// <summary>Guarda a última troca da conversa (as mais antigas saem).</summary>
    public void RecordExchange(string you, string reply)
    {
        static string Cut(string t) => t.Length > MaxExchangeText ? t[..MaxExchangeText] : t;
        lock (_gate)
        {
            _recent.Add(new Exchange(DateTime.UtcNow, Cut(Secrets.Redact(you.Trim())), Cut(Secrets.Redact(reply.Trim()))));
            if (_recent.Count > MaxExchanges) _recent.RemoveRange(0, _recent.Count - MaxExchanges);
            Write(_conversationPath, _recent);
        }
    }

    public void ClearConversation()
    {
        lock (_gate)
        {
            _recent = [];
            Write(_conversationPath, _recent);
        }
    }

    /// <summary>
    /// Cópia que o app guarda (o disco do Render grátis é apagado a cada reinício;
    /// o celular não). Vai pro app depois de cada resposta e volta quando ele conecta.
    /// </summary>
    public JsonObject Backup()
    {
        lock (_gate)
        {
            return new JsonObject
            {
                ["memoria"] = JsonSerializer.SerializeToNode(_facts),
                ["conversa"] = JsonSerializer.SerializeToNode(_recent),
            };
        }
    }

    /// <summary>
    /// Junta a cópia do app com o que o servidor tem: fatos somam (sem repetir);
    /// conversa junta pelas datas e fica com as mais recentes. Devolve true se mudou algo.
    /// </summary>
    public bool Restore(JsonObject? backup)
    {
        if (backup is null) return false;
        List<string> facts;
        List<Exchange> recent;
        try
        {
            facts = backup["memoria"]?.Deserialize<List<string>>() ?? [];
            recent = backup["conversa"]?.Deserialize<List<Exchange>>() ?? [];
        }
        catch (JsonException)
        {
            return false;
        }
        var changed = false;
        foreach (var fact in facts.Where(f => !string.IsNullOrWhiteSpace(f)))
            changed |= Add(fact);
        lock (_gate)
        {
            var merged = _recent.Concat(recent.Where(e => e.Voce is not null && e.Pimpolho is not null))
                .DistinctBy(e => (e.Quando, e.Voce))
                .OrderBy(e => e.Quando)
                .TakeLast(MaxExchanges)
                .ToList();
            if (!merged.SequenceEqual(_recent))
            {
                _recent = merged;
                Write(_conversationPath, _recent);
                changed = true;
            }
        }
        if (changed) Restores++;
        return changed;
    }

    /// <summary>Bloco pra uma conversa NOVA (ex: depois de reiniciar): as últimas trocas, pra retomar o assunto.</summary>
    public string RecentBlock(int count = 12)
    {
        var recent = Recent.TakeLast(count).ToList();
        if (recent.Count == 0) return "";
        return "<conversa_recente>\n" +
               string.Join("\n", recent.Select(e => $"[{e.Quando.AddHours(-3):dd/MM HH:mm}] Dono: {e.Voce}\nVocê: {e.Pimpolho}")) +
               "\n</conversa_recente>\n";
    }

    public IReadOnlyList<string> Facts
    {
        get { lock (_gate) return _facts.ToList(); }
    }

    /// <summary>Guarda um fato novo (ignora repetido). Os mais antigos saem quando passa do limite.</summary>
    public bool Add(string fact)
    {
        fact = fact.Trim();
        // Segredo nunca vai pra memória, nem apagado.
        if (fact.Length == 0 || Secrets.Contains(fact) || fact.Contains(Secrets.Mark)) return false;
        if (fact.Length > MaxFactLength) fact = fact[..MaxFactLength];
        lock (_gate)
        {
            if (_facts.Any(f => string.Equals(f, fact, StringComparison.OrdinalIgnoreCase))) return false;
            _facts.Add(fact);
            if (_facts.Count > MaxFacts) _facts.RemoveRange(0, _facts.Count - MaxFacts);
            Save();
            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _facts = [];
            Save();
        }
    }

    /// <summary>Bloco pro prompt; vazio se não há nada guardado.</summary>
    public string PromptBlock()
    {
        var facts = Facts;
        if (facts.Count == 0) return "";
        return "\n\nO que você já sabe sobre seu dono (memória de conversas anteriores):\n" +
               string.Join("\n", facts.Select(f => "- " + f));
    }

    private void Save() => Write(_path, _facts);

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, path, overwrite: true);
    }

    private static T? Load<T>(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
