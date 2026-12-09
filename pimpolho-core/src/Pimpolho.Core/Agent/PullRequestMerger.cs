using System.Text.Json;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Agent;

/// <summary>Resultado de "aplicar" um pull request do agente.</summary>
public sealed record MergeOutcome(bool Merged, string Message, string? Sha = null, bool AppChanged = false,
    bool ClosedOnGitHub = false);

/// <summary>
/// Auto-desenvolvimento: o dono pede uma mudança no Pimpolho -> o agente de
/// código abre um pull request -> o CI roda os testes nele -> o dono diz
/// "pode aplicar" (e confirma na tela) -> aqui o pull request entra no main.
///
/// Travas: só pull request ABERTO feito pelo agente (branch pimpolho/...), e só
/// com TODOS os testes do CI verdes. Testes rodando ou vermelhos: não aplica e
/// diz o porquê. Depois do merge, o CI publica a atualização do app (uns 10 min)
/// e o servidor do cérebro se atualiza sozinho.
/// </summary>
public sealed class PullRequestMerger(
    AgentOptions options, ICommandRunner runner, ProjectQueue queue, NoticeBoard notices,
    ILogger<PullRequestMerger> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string[] OkConclusions = ["SUCCESS", "SKIPPED", "NEUTRAL"];

    /// <summary>Pedido com pull request aberto que combina com o título (ou o mais recente).</summary>
    public static ProjectRequest? Find(IReadOnlyList<ProjectRequest> all, string? title)
    {
        var open = all.Where(r => r.Status == ProjectStatus.PullRequest && r.PrUrl is not null).ToList();
        if (open.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(title))
        {
            var match = open.LastOrDefault(r => r.Title.Contains(title.Trim(), StringComparison.OrdinalIgnoreCase)
                                             || title.Contains(r.Title, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return open.OrderBy(r => r.UpdatedAt).Last();
    }

    public async Task<MergeOutcome> ApplyAsync(string? title, CancellationToken ct)
    {
        var request = Find(await queue.ListAsync(ct), title);
        if (request is null)
            return new(false, "Não tenho nenhuma mudança pronta esperando pra aplicar.");

        var outcome = await MergeAsync(request.PrUrl!, ct);
        if (!outcome.Merged)
        {
            // Já aplicado ou fechado direto no GitHub: acerta o estado pra sair do painel.
            if (outcome.ClosedOnGitHub) await RefreshClosedAsync(ct);
            return outcome;
        }

        await queue.SaveAsync(request with { Status = ProjectStatus.Applied, UpdatedAt = DateTime.UtcNow }, ct);
        await notices.BroadcastProjectsAsync(await queue.ListAsync(ct), ct);
        if (outcome.AppChanged && outcome.Sha is not null)
            _ = Task.Run(() => WatchUpdateAsync(request.Title, outcome.Sha), CancellationToken.None);
        return outcome;
    }

    /// <summary>
    /// Pull requests do agente que o dono aplicou ou fechou direto no GitHub (fora da conversa)
    /// ficavam "pr_aberto" pra sempre no painel de alertas e no selo do sino. Aqui pergunta ao
    /// GitHub e acerta: MERGED vira aplicado, CLOSED vira fechado. Devolve quantos mudaram.
    /// </summary>
    public async Task<int> RefreshClosedAsync(CancellationToken ct)
    {
        var changed = 0;
        foreach (var r in (await queue.ListAsync(ct)).Where(r => r.Status == ProjectStatus.PullRequest && r.PrUrl is not null))
        {
            var view = await Gh(["pr", "view", r.PrUrl!, "--json", "state"], ct);
            var state = view is { } v && v.TryGetProperty("state", out var s) ? s.GetString() : null;
            var status = state switch { "MERGED" => ProjectStatus.Applied, "CLOSED" => ProjectStatus.Closed, _ => null };
            if (status is null) continue;
            await queue.SaveAsync(r with { Status = status }, ct);
            changed++;
        }
        if (changed > 0) await notices.BroadcastProjectsAsync(await queue.ListAsync(ct), ct);
        return changed;
    }

    public async Task<MergeOutcome> MergeAsync(string prUrl, CancellationToken ct)
    {
        var view = await Gh(["pr", "view", prUrl, "--json", "state,headRefName,statusCheckRollup,files"], ct);
        if (view is null) return new(false, "Não consegui ver o pull request no GitHub agora. Tenta daqui a pouco?");
        var root = view.Value;

        if (root.GetProperty("state").GetString() != "OPEN")
            return new(false, "Essa mudança já foi aplicada ou fechada.", ClosedOnGitHub: true);
        if (root.GetProperty("headRefName").GetString()?.StartsWith("pimpolho/") != true)
            return new(false, "Só aplico mudanças feitas pelo meu agente de código.");

        var (pending, failed) = Checks(root.GetProperty("statusCheckRollup"));
        if (failed.Count > 0)
            return new(false, $"Não vou aplicar: os testes falharam ({string.Join(", ", failed)}). Posso pedir pro agente corrigir.");
        if (pending)
            return new(false, "Os testes dessa mudança ainda estão rodando. Me pede de novo daqui a uns minutos.");

        var merge = await runner.RunAsync(options.GhCommand, ["pr", "merge", prUrl, "--squash", "--delete-branch"],
            Path.GetTempPath(), null, Timeout, ct);
        if (!merge.Ok)
        {
            logger.LogWarning("Merge de {Url} falhou: {Error}", prUrl, merge.Describe());
            return new(false, "O GitHub não deixou aplicar (pode ter conflito com outra mudança).");
        }

        var appChanged = root.GetProperty("files").EnumerateArray()
            .Any(f => f.GetProperty("path").GetString()?.StartsWith("pimpolho-app/") == true);
        var after = await Gh(["pr", "view", prUrl, "--json", "mergeCommit"], ct);
        var sha = after is { } a && a.TryGetProperty("mergeCommit", out var mc) && mc.ValueKind == JsonValueKind.Object
            ? mc.GetProperty("oid").GetString() : null;
        logger.LogInformation("Auto-desenvolvimento: {Url} aplicado ({Sha})", prUrl, sha);
        return new(true, appChanged
            ? "Apliquei! Em uns dez minutos minha versão nova fica pronta; eu te aviso pra eu me atualizar."
            : "Apliquei! Foi só no meu cérebro, então entra sozinho quando o servidor reiniciar, em alguns minutos.",
            sha, appChanged);
    }

    /// <summary>
    /// (pendente, nomes que falharam). Sem nenhum check ainda conta como pendente:
    /// o CI pode não ter começado.
    /// </summary>
    public static (bool Pending, List<string> Failed) Checks(JsonElement rollup)
    {
        var failed = new List<string>();
        var pending = rollup.ValueKind != JsonValueKind.Array || rollup.GetArrayLength() == 0;
        if (rollup.ValueKind != JsonValueKind.Array) return (pending, failed);
        foreach (var check in rollup.EnumerateArray())
        {
            var name = check.TryGetProperty("name", out var n) ? n.GetString()
                : check.TryGetProperty("context", out var c) ? c.GetString() : "?";
            if (check.TryGetProperty("state", out var state) && !check.TryGetProperty("status", out _))
            {
                // StatusContext (status antigo do GitHub): SUCCESS, PENDING, FAILURE, ERROR
                var s = state.GetString();
                if (s is "PENDING" or "EXPECTED") pending = true;
                else if (s != "SUCCESS") failed.Add(name ?? "?");
                continue;
            }
            var status = check.TryGetProperty("status", out var st) ? st.GetString() : null;
            if (status != "COMPLETED") { pending = true; continue; }
            var conclusion = check.TryGetProperty("conclusion", out var cl) ? cl.GetString() : null;
            if (!OkConclusions.Contains(conclusion)) failed.Add(name ?? "?");
        }
        return (pending, failed);
    }

    /// <summary>Espera o CI publicar a atualização do app com este commit e avisa o dono.</summary>
    private async Task WatchUpdateAsync(string title, string sha)
    {
        var deadline = DateTime.UtcNow.AddMinutes(40);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(60));
            try
            {
                var json = await Http.GetStringAsync($"{options.UpdateInfoUrl}?t={DateTime.UtcNow.Ticks}");
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("commit", out var commit) && commit.GetString() == sha)
                {
                    var version = doc.RootElement.TryGetProperty("versao", out var v) ? v.ToString() : "nova";
                    await notices.PostAsync(
                        $"Minha versão {version} ficou pronta, com {title}! Quer que eu me atualize agora?",
                        null, null, CancellationToken.None);
                    return;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                logger.LogDebug("Ainda sem a atualização: {Error}", ex.Message);
            }
        }
        logger.LogWarning("A atualização de {Title} não apareceu em 40 min.", title);
    }

    private async Task<JsonElement?> Gh(IReadOnlyList<string> args, CancellationToken ct)
    {
        var result = await runner.RunAsync(options.GhCommand, args, Path.GetTempPath(), null, Timeout, ct);
        if (!result.Ok)
        {
            logger.LogWarning("gh {Args} falhou: {Error}", string.Join(' ', args), result.Describe());
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(result.Stdout);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
