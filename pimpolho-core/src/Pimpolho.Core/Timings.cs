using System.Collections.Concurrent;

namespace Pimpolho.Core;

/// <summary>
/// Quanto cada etapa leva (últimas 10 vezes), pra achar a lentidão sem caçar log:
/// aparece no /health como "tempos_ms".
/// </summary>
public sealed class Timings
{
    private readonly ConcurrentDictionary<string, Queue<long>> _samples = new();

    public void Record(string step, long ms)
    {
        var queue = _samples.GetOrAdd(step, _ => new Queue<long>());
        lock (queue)
        {
            queue.Enqueue(ms);
            while (queue.Count > 10) queue.Dequeue();
        }
    }

    /// <summary>Por etapa: última, média e maior das últimas 10.</summary>
    public Dictionary<string, object> Snapshot() => _samples.ToDictionary(kv => kv.Key, kv =>
    {
        lock (kv.Value)
        {
            var all = kv.Value.ToArray();
            return (object)new { ultima = all[^1], media = (long)all.Average(), maior = all.Max(), vezes = all.Length };
        }
    });
}
