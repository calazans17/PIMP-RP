using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pimpolho.Core.Sessions;

/// <summary>Um aviso que o Pimpolho dá por conta própria (projeto pronto, resultado de rotina).</summary>
public sealed record Notice(string Speech, string? Title, string? Text, DateTime CreatedAt);

/// <summary>
/// Caixa de avisos: se o app estiver aberto, o Pimpolho fala na hora; se não,
/// o aviso fica guardado em disco e sai quando o app conectar de novo.
/// </summary>
public sealed class NoticeBoard(string dir, SessionHub hub, ILogger<NoticeBoard>? logger = null)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task PostAsync(string speech, string? title, string? text, CancellationToken ct)
    {
        var notice = new Notice(speech, title, text, DateTime.UtcNow);
        if (hub.Count > 0)
        {
            await DeliverAsync(notice, (name, args) => hub.BroadcastActionAsync(name, args, ct));
            return;
        }
        await _lock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}"[..40] + ".json");
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(notice), ct);
            logger?.LogInformation("Aviso guardado pra quando o app abrir: {Speech}", speech);
        }
        finally { _lock.Release(); }
    }

    /// <summary>Entrega os avisos guardados pra uma conexão que acabou de abrir.</summary>
    public async Task FlushAsync(Func<string, JsonObject, Task> send, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.json").Order())
            {
                Notice? notice;
                try { notice = JsonSerializer.Deserialize<Notice>(await File.ReadAllTextAsync(file, ct)); }
                catch (JsonException) { notice = null; }
                if (notice is not null) await DeliverAsync(notice, send);
                File.Delete(file);
            }
        }
        finally { _lock.Release(); }
    }

    /// <summary>Avisos guardados (ainda não entregues), do mais antigo pro mais novo, sem apagar nada.</summary>
    public async Task<List<Notice>> ListAsync(CancellationToken ct)
    {
        var result = new List<Notice>();
        await _lock.WaitAsync(ct);
        try
        {
            if (!Directory.Exists(dir)) return result;
            foreach (var file in Directory.GetFiles(dir, "*.json").Order())
            {
                try
                {
                    var notice = JsonSerializer.Deserialize<Notice>(await File.ReadAllTextAsync(file, ct));
                    if (notice is not null) result.Add(notice);
                }
                catch (JsonException) { }
            }
        }
        finally { _lock.Release(); }
        return result;
    }

    public int PendingCount => Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Length : 0;

    private static async Task DeliverAsync(Notice notice, Func<string, JsonObject, Task> send)
    {
        await send("falar", new JsonObject { ["texto"] = Cut(notice.Speech, 300) });
        if (!string.IsNullOrWhiteSpace(notice.Text))
            await send("mostrar_painel", new JsonObject
            {
                ["titulo"] = Cut(notice.Title ?? "Pimpolho", 80),
                ["texto"] = Cut(notice.Text, 2000),
            });
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
