using Pimpolho.Core.Protocol;

namespace Pimpolho.Core.Brain;

public sealed record BrainTurn(string Text, PimpolhoStatus? Status);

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
