using Pimpolho.Core.Protocol;

namespace Pimpolho.Core.Brain;

/// <param name="Canal">Por onde o dono falou, quando não é o app (ex.: "alexa").</param>
public sealed record BrainTurn(string Text, PimpolhoStatus? Status, string? Canal = null)
{
    /// <summary>O texto como fica no registro da conversa: marcado quando veio de fora do app.</summary>
    public string Registro => Canal == "alexa" ? $"(pela Alexa) {Text}" : Text;
}

/// <summary>Um cérebro por conexão: guarda a conversa daquela sessão.</summary>
public interface IBrain
{
    string Name { get; }

    Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct);

    void Reset();
}

public interface IBrainFactory
{
    string Name { get; }

    IBrain Create();
}
