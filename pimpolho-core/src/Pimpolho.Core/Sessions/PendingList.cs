using System.Text.Json.Nodes;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Sessions;

/// <summary>
/// A lista do painel de alertas do app: tudo que o Pimpolho mandou pro dono e
/// ainda está pendente. Cada item tem tipo (aviso, resultado, pr, pedido),
/// título, status e, quando existe, texto e link.
/// </summary>
public static class PendingList
{
    public static async Task<JsonArray> BuildAsync(ProjectQueue queue, NoticeBoard notices, CancellationToken ct)
    {
        var items = new JsonArray();

        // Avisos guardados: com texto é resultado de rotina/projeto; sem texto, só um aviso falado.
        foreach (var n in await notices.ListAsync(ct))
        {
            var hasText = !string.IsNullOrWhiteSpace(n.Text);
            items.Add(Item(hasText ? "resultado" : "aviso", n.Title ?? n.Speech, "não visto", hasText ? n.Text : n.Speech, null));
        }

        // Pedidos de projeto que ainda pedem algo do dono ou do agente (concluídos e aplicados saem da lista).
        foreach (var p in (await queue.ListAsync(ct)).AsEnumerable().Reverse())
        {
            var item = p.Status switch
            {
                ProjectStatus.PullRequest => Item("pr", p.Title, "aberto, pronto pra aplicar", p.Summary, p.PrUrl),
                ProjectStatus.Pending => Item("pedido", p.Title, "aguardando o agente", null, null),
                ProjectStatus.Running => Item("pedido", p.Title, "em andamento", null, null),
                ProjectStatus.Failed => Item("pedido", p.Title, "falhou", p.Error, null),
                _ => null,
            };
            if (item is not null) items.Add(item);
        }
        return items;
    }

    private static JsonObject Item(string kind, string title, string status, string? text, string? link)
    {
        var item = new JsonObject { ["tipo"] = kind, ["titulo"] = Cut(title, 80), ["status"] = status };
        if (!string.IsNullOrWhiteSpace(text)) item["texto"] = Cut(text, 400);
        if (!string.IsNullOrWhiteSpace(link)) item["link"] = link;
        return item;
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
