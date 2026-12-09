using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>Lista de pendências do painel de alertas do app.</summary>
public class PendingListTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Lista_avisos_guardados_pull_requests_e_pedidos_pendentes_sem_apagar_nada()
    {
        var notices = new NoticeBoard(Path.Combine(_dir.Path, "avisos"), new SessionHub());
        var queue = new ProjectQueue(Path.Combine(_dir.Path, "projetos"));
        await notices.PostAsync("Terminei a rotina de vagas.", "Vagas", "1. Vaga A", CancellationToken.None);
        await notices.PostAsync("Cuidado com o servidor!", null, null, CancellationToken.None);

        async Task Add(string title, string status, string? pr = null, string? error = null)
        {
            var id = await queue.EnqueueAsync(title, "descrição", CancellationToken.None);
            var request = (await queue.ListAsync(CancellationToken.None)).Single(r => r.Id == id);
            await queue.SaveAsync(request with { Status = status, PrUrl = pr, Error = error }, CancellationToken.None);
        }
        await Add("Site novo", ProjectStatus.PullRequest, "https://github.com/x/y/pull/1");
        await Add("Robô", ProjectStatus.Running);
        await Add("Quebrado", ProjectStatus.Failed, error: "deu ruim");
        await Add("Já aplicado", ProjectStatus.Applied);

        var items = await PendingList.BuildAsync(queue, notices, CancellationToken.None);

        Assert.Equal(5, items.Count);
        Assert.Equal(["resultado", "aviso", "pr", "pedido", "pedido"], items.Select(i => (string)i!["tipo"]!));
        var pr = items.Single(i => (string)i!["tipo"]! == "pr")!;
        Assert.Equal("Site novo", (string)pr["titulo"]!);
        Assert.Equal("https://github.com/x/y/pull/1", (string)pr["link"]!);
        Assert.Contains("deu ruim", items.Select(i => (string?)i!["texto"]));
        Assert.Equal(2, notices.PendingCount);  // só olhou: os avisos continuam guardados
    }
}
