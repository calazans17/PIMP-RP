using System.Text.Json;

namespace Pimpolho.Core.Brain;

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

    private readonly string _path;
    private readonly object _gate = new();
    private List<string> _facts;

    public MemoryStore(string path)
    {
        _path = path;
        _facts = Load(path);
    }

    public IReadOnlyList<string> Facts
    {
        get { lock (_gate) return _facts.ToList(); }
    }

    /// <summary>Guarda um fato novo (ignora repetido). Os mais antigos saem quando passa do limite.</summary>
    public bool Add(string fact)
    {
        fact = fact.Trim();
        if (fact.Length == 0) return false;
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

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_facts, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, _path, overwrite: true);
    }

    private static List<string> Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
