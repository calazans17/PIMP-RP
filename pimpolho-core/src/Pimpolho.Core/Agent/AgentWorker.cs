using System.Text.Json.Nodes;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Agent;

/// <summary>
/// Fica de olho na fila de projetos e faz um pedido por vez. Avisa o Pimpolho
/// quando começa e quando termina (ele fala e mostra o link do pull request).
/// </summary>
public sealed class AgentWorker(
    AgentOptions options, ProjectQueue queue, ProjectAgent agent, SessionHub hub, NoticeBoard notices,
    ILogger<AgentWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("Agente de código desligado (Agent:Enabled = false). Pedidos ficam na fila.");
            return;
        }
        var repos = options.Repos.Keys.Concat(options.GitHubRepos.Keys).Distinct().ToList();
        logger.LogInformation("Agente de código ligado. Repositórios: {Repos}",
            repos.Count == 0 ? "(nenhum — só projetos novos)" : string.Join(", ", repos));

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
        await notices.BroadcastProjectsAsync(await queue.ListAsync(ct), ct);

        var done = await agent.RunAsync(running, ct);
        await queue.SaveAsync(done, ct);
        await notices.BroadcastProjectsAsync(await queue.ListAsync(ct), ct);

        // O resultado vai pela caixa de avisos: se o app estiver fechado, ele conta quando abrir.
        switch (done.Status)
        {
            case ProjectStatus.PullRequest:
                await notices.PostAsync($"Terminei o projeto {done.Title}! Abri um pull request pra você revisar.",
                    $"Pull request: {done.Title}", $"{done.PrUrl}\n\n{done.Summary}", ct, "pr");
                break;
            case ProjectStatus.Published:
                await notices.PostAsync($"Terminei o projeto {done.Title}! Criei um repositório novo no seu GitHub.",
                    $"Projeto novo: {done.Title}", $"{done.RepoUrl}\n\n{done.Summary}", ct);
                break;
            case ProjectStatus.LocalReady:
                await notices.PostAsync($"Terminei o projeto {done.Title}! Ficou numa pasta nova no PC.",
                    $"Projeto novo: {done.Title}", $"{done.LocalPath}\n\n{done.Summary}", ct);
                break;
            default:
                await notices.PostAsync($"Não consegui terminar o projeto {done.Title}.",
                    $"Projeto com problema: {done.Title}", done.Error ?? "Erro desconhecido.", ct, "pendencia");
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
}
