using System.Text.Json.Nodes;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Agent;

/// <summary>
/// Fica de olho na fila de projetos e faz um pedido por vez. Avisa o Pimpolho
/// quando começa e quando termina (ele fala e mostra o link do pull request).
/// </summary>
public sealed class AgentWorker(
    AgentOptions options, ProjectQueue queue, ProjectAgent agent, SessionHub hub, ILogger<AgentWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("Agente de código desligado (Agent:Enabled = false). Pedidos ficam na fila.");
            return;
        }
        logger.LogInformation("Agente de código ligado. Repositórios: {Repos}",
            options.Repos.Count == 0 ? "(nenhum — só projetos novos)" : string.Join(", ", options.Repos.Keys));

        await RecoverInterruptedAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro no agente de código");
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.PollSeconds)), stoppingToken)
                .ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    /// <summary>Faz o próximo pedido da fila, se houver. Devolve true se fez algum.</summary>
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        var next = (await queue.ListAsync(ct)).FirstOrDefault(r => r.Status == ProjectStatus.Pending);
        if (next is null) return false;

        var running = next with { Status = ProjectStatus.Running };
        await queue.SaveAsync(running, ct);
        await Say($"Comecei o projeto {next.Title}. Te aviso quando terminar.", ct);

        var done = await agent.RunAsync(running, ct);
        await queue.SaveAsync(done, ct);

        switch (done.Status)
        {
            case ProjectStatus.PullRequest:
                await Say($"Terminei o projeto {done.Title}! Abri um pull request pra você revisar.", ct);
                await Panel($"Pull request: {done.Title}", $"{done.PrUrl}\n\n{done.Summary}", ct);
                break;
            case ProjectStatus.LocalReady:
                await Say($"Terminei o projeto {done.Title}! Ficou numa pasta nova no PC.", ct);
                await Panel($"Projeto novo: {done.Title}", $"{done.LocalPath}\n\n{done.Summary}", ct);
                break;
            default:
                await Say($"Não consegui terminar o projeto {done.Title}.", ct);
                await Panel($"Projeto com problema: {done.Title}", done.Error ?? "Erro desconhecido.", ct);
                break;
        }
        return true;
    }

    private async Task RecoverInterruptedAsync(CancellationToken ct)
    {
        foreach (var request in (await queue.ListAsync(ct)).Where(r => r.Status == ProjectStatus.Running))
        {
            await queue.SaveAsync(request with
            {
                Status = ProjectStatus.Failed,
                Error = "O Core foi desligado no meio deste pedido. Peça de novo se ainda quiser.",
            }, ct);
        }
    }

    private Task Say(string text, CancellationToken ct) =>
        hub.BroadcastActionAsync("falar", new JsonObject { ["texto"] = text }, ct);

    private Task Panel(string title, string text, CancellationToken ct) =>
        hub.BroadcastActionAsync("mostrar_painel", new JsonObject
        {
            ["titulo"] = title.Length > 80 ? title[..80] : title,
            ["texto"] = text.Length > 2000 ? text[..2000] : text,
        }, ct);
}
