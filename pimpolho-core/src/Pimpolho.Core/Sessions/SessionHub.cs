using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace Pimpolho.Core.Sessions;

/// <summary>
/// Sessões abertas (normalmente uma: o Pimpolho do PC ou do celular). Serve
/// pra o Core falar por conta própria, sem ser resposta a uma mensagem — ex:
/// o agente avisando que o pull request ficou pronto.
/// </summary>
public sealed class SessionHub
{
    private readonly ConcurrentDictionary<Guid, BrainSession> _sessions = new();

    public int Count => _sessions.Count;

    public Guid Add(BrainSession session)
    {
        var id = Guid.NewGuid();
        _sessions[id] = session;
        return id;
    }

    public void Remove(Guid id) => _sessions.TryRemove(id, out _);

    public async Task BroadcastActionAsync(string name, JsonObject args, CancellationToken ct)
    {
        foreach (var session in _sessions.Values)
        {
            try
            {
                await session.SendSpontaneousActionAsync(name, (JsonObject)args.DeepClone(), ct);
            }
            catch (Exception)
            {
                // Conexão caindo: a sessão some sozinha quando fechar.
            }
        }
    }
}
