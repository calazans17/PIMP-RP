using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Pimpolho.Core.Alexa;

/// <summary>
/// As falas em MP3 que a Echo vai buscar: a Alexa só toca áudio de um endereço HTTPS,
/// então a fala da Thalita fica aqui uns minutos com um nome aleatório (ninguém adivinha)
/// e some sozinha. As risadinhas ficam fixas.
/// </summary>
public sealed class AlexaAudio(Func<DateTimeOffset>? clock = null)
{
    public static readonly TimeSpan Validade = TimeSpan.FromMinutes(10);
    private const int MaxFalas = 200;

    private readonly ConcurrentDictionary<string, (byte[] Mp3, DateTimeOffset Quando)> _falas = new();
    private readonly ConcurrentDictionary<string, string> _porTexto = new();
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public static readonly IReadOnlyList<string> Risadas = ["risada-0", "risada-1", "risada-2"];
    private static readonly ConcurrentDictionary<string, byte[]?> SonsFixos = new();

    /// <summary>Guarda a fala e devolve o nome dela (o mesmo texto reaproveita o MP3).</summary>
    public string Guardar(string texto, byte[] mp3)
    {
        Limpar();
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _falas[id] = (mp3, _clock());
        _porTexto[texto] = id;
        return id;
    }

    /// <summary>Fala que já foi gerada há pouco (ex.: "Oi! Pode falar."), pra não pedir de novo à Azure.</summary>
    public string? JaTem(string texto) =>
        _porTexto.TryGetValue(texto, out var id) && Pegar(id) is not null ? id : null;

    public byte[]? Pegar(string id)
    {
        if (Risadas.Contains(id)) return SomFixo(id);
        if (!_falas.TryGetValue(id, out var fala)) return null;
        if (_clock() - fala.Quando <= Validade) return fala.Mp3;
        _falas.TryRemove(id, out _);
        return null;
    }

    private void Limpar()
    {
        var agora = _clock();
        foreach (var (id, fala) in _falas)
            if (agora - fala.Quando > Validade) _falas.TryRemove(id, out _);
        // Muita fala junta (não devia): joga fora as mais velhas.
        foreach (var velha in _falas.OrderBy(f => f.Value.Quando).Take(Math.Max(0, _falas.Count - MaxFalas)))
            _falas.TryRemove(velha.Key, out _);
        foreach (var (texto, id) in _porTexto)
            if (!_falas.ContainsKey(id)) _porTexto.TryRemove(texto, out _);
    }

    private static byte[]? SomFixo(string nome) => SonsFixos.GetOrAdd(nome, n =>
    {
        using var stream = typeof(AlexaAudio).Assembly.GetManifestResourceStream($"Pimpolho.Core.Alexa.{n}.mp3");
        if (stream is null) return null;
        using var copia = new MemoryStream();
        stream.CopyTo(copia);
        return copia.ToArray();
    });
}
