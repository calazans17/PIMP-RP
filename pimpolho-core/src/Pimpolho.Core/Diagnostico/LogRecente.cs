using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Pimpolho.Core.Brain;

namespace Pimpolho.Core.Diagnostico;

/// <summary>
/// As últimas linhas de log na memória, pra ler pelo /admin/logs sem entrar na VM (o dono nem
/// sempre consegue abrir o terminal). Segredo que escapar pro log sai apagado.
/// </summary>
public sealed class LogRecente
{
    public const int Max = 3000;
    private readonly ConcurrentQueue<string> _linhas = new();

    public void Add(string linha)
    {
        _linhas.Enqueue(Secrets.Redact(linha));
        while (_linhas.Count > Max) _linhas.TryDequeue(out _);
    }

    /// <summary>As últimas <paramref name="quantas"/> linhas que contêm o filtro (sem diferenciar maiúscula).</summary>
    public IReadOnlyList<string> Ultimas(int quantas, string? filtro)
    {
        var todas = _linhas.ToArray().AsEnumerable();
        if (!string.IsNullOrWhiteSpace(filtro))
        {
            var partes = filtro.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            todas = todas.Where(l => partes.Any(p => l.Contains(p, StringComparison.OrdinalIgnoreCase)));
        }
        var lista = todas.ToList();
        return lista.Skip(Math.Max(0, lista.Count - Math.Clamp(quantas, 1, Max))).ToList();
    }

    /// <summary>Senha do /admin: a mesma do app (Pimpolho:Token). Sem senha configurada, fica desligado.</summary>
    public static bool Autorizado(string? senhaConfigurada, string? authorization)
    {
        if (string.IsNullOrEmpty(senhaConfigurada) || authorization is null) return false;
        const string prefixo = "Bearer ";
        if (!authorization.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase)) return false;
        var enviada = Encoding.UTF8.GetBytes(authorization[prefixo.Length..].Trim());
        return CryptographicOperations.FixedTimeEquals(enviada, Encoding.UTF8.GetBytes(senhaConfigurada));
    }
}

public sealed class LogRecenteProvider(LogRecente destino) : ILoggerProvider
{
    public ILogger CreateLogger(string categoria) => new Registro(destino, categoria);
    public void Dispose() { }

    private sealed class Registro(LogRecente destino, string categoria) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => nivel >= LogLevel.Information;

        public void Log<TState>(LogLevel nivel, EventId id, TState state, Exception? erro, Func<TState, Exception?, string> formatar)
        {
            if (!IsEnabled(nivel)) return;
            var curta = categoria[(categoria.LastIndexOf('.') + 1)..];
            var texto = $"{DateTime.UtcNow:dd/MM HH:mm:ss} {nivel.ToString()[..4].ToLowerInvariant()} {curta}: {formatar(state, erro)}";
            if (erro is not null) texto += $" | {erro.GetType().Name}: {erro.Message}";
            destino.Add(texto);
        }
    }
}
