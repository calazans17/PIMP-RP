using System.Text.Json.Nodes;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Pra onde o cérebro manda o que decidiu. Na prática é a sessão WebSocket
/// com o Godot; nos testes, um fake que só anota.
/// </summary>
public interface IActionSink
{
    Task SendActionAsync(string name, JsonObject args, CancellationToken ct);

    /// <summary>Mostra um pedido de confirmação na tela do Pimpolho e espera a resposta (false se expirar).</summary>
    Task<bool> RequestConfirmationAsync(string title, string summary, CancellationToken ct);
}
