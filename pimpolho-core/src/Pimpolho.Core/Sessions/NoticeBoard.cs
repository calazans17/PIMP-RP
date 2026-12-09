using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pimpolho.Core.Sessions;

/// <summary>
/// Um aviso que o Pimpolho dá por conta própria (projeto pronto, resultado de rotina).
/// <paramref name="Kind"/> diz em que grupo ele aparece no painel de alertas do app:
/// "aviso", "pr" (pull request), "pendencia" (projeto ou rotina que falhou) ou "rotina".
/// </summary>
public sealed record Notice(string Speech, string? Title, string? Text, DateTime CreatedAt, string Kind = "aviso");

/// <summary>
/// Caixa de avisos: se o app estiver aberto, o Pimpolho fala na hora; se não,
/// o aviso fica guardado em disco e sai quando o app conectar de novo.
/// </summary>
public sealed class NoticeBoard(string dir, SessionHub hub, ILogger<NoticeBoard>? logger = null)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task PostAsync(string speech, string? title, string? text, CancellationToken ct,
        string kind = "aviso")
    {
        var notice = new Notice(speech, title, text, DateTime.UtcNow, kind);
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

    /// <summary>
    /// Itens pendentes do painel de alertas do app: pedidos em andamento, com pull request
    /// aberto ou que falharam. O app troca a lista inteira a cada envio (lista vazia limpa).
    /// </summary>
    public static JsonObject PendingProjects(IEnumerable<Tasks.ProjectRequest> all)
    {
        var items = new JsonArray();
        foreach (var r in all.Where(r => r.Status is Tasks.ProjectStatus.Running or Tasks.ProjectStatus.PullRequest
                                                   or Tasks.ProjectStatus.Failed).TakeLast(20))
            items.Add(new JsonObject
            {
                ["titulo"] = Cut(r.Title, 80),
                ["estado"] = r.Status,
                ["url"] = r.PrUrl ?? "",
            });
        return new JsonObject { ["itens"] = items };
    }

    /// <summary>Manda a lista de pendências pro app (se ele estiver aberto; senão ele recebe ao conectar).</summary>
    public Task BroadcastProjectsAsync(IEnumerable<Tasks.ProjectRequest> all, CancellationToken ct) =>
        hub.BroadcastActionAsync("projetos", PendingProjects(all), ct);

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
        // O app guarda este no histórico do painel de alertas (e conta no selo).
        await send("alerta", new JsonObject
        {
            ["tipo"] = notice.Kind,
            ["titulo"] = Cut(notice.Title ?? notice.Speech, 80),
            ["texto"] = Cut(notice.Text ?? notice.Speech, 2000),
            ["quando"] = notice.CreatedAt.ToString("o"),
        });
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
