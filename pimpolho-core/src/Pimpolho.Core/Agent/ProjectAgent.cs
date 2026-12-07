using System.Text.Json;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Agent;

/// <summary>
/// Faz UM pedido de projeto do começo ao fim:
///
/// Repositório conhecido: cópia isolada (git worktree) num branch
/// pimpolho/{id} a partir do branch principal do GitHub -> Claude Code faz a
/// mudança -> commit -> push do branch -> pull request. Nada toca a pasta onde
/// você trabalha nem o main; quem decide se entra é você, no merge.
///
/// Projeto novo: pasta nova com git init -> Claude Code -> commit local.
/// </summary>
public sealed class ProjectAgent(AgentOptions options, ICommandRunner runner, ILogger<ProjectAgent> logger)
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(5);

    public async Task<ProjectRequest> RunAsync(ProjectRequest request, CancellationToken ct)
    {
        try
        {
            return request.Repo is null
                ? await RunNewProjectAsync(request, ct)
                : await RunInRepoAsync(request, ct);
        }
        catch (AgentException ex)
        {
            logger.LogWarning("Pedido {Id} falhou: {Error}", request.Id, ex.Message);
            return request with { Status = ProjectStatus.Failed, Error = ex.Message };
        }
    }

    private async Task<ProjectRequest> RunInRepoAsync(ProjectRequest request, CancellationToken ct)
    {
        var repoPath = await RepoPathAsync(request.Repo!, ct);

        var branch = $"pimpolho/{request.Id}";
        var worktree = Path.GetFullPath(Path.Combine(Workspace, "copias", request.Id));

        await Git(repoPath, ["fetch", "origin"], ct);
        var baseRef = await DefaultBranchAsync(repoPath, ct);
        Directory.CreateDirectory(Path.GetDirectoryName(worktree)!);
        await Git(repoPath, ["worktree", "add", "-b", branch, worktree, baseRef], ct);

        try
        {
            var summary = await RunClaudeAsync(request, worktree, ct);
            await CommitAllAsync(worktree, request, ct);
            await Git(worktree, ["push", "-u", "origin", branch], ct);

            var baseName = baseRef.StartsWith("origin/") ? baseRef["origin/".Length..] : baseRef;
            var pr = await runner.RunAsync(options.GhCommand,
                ["pr", "create", "--base", baseName, "--head", branch, "--title", $"Pimpolho: {request.Title}",
                 "--body", PrBody(request, summary)],
                worktree, null, GitTimeout, ct);
            if (!pr.Ok)
                throw new AgentException($"Branch {branch} enviado, mas o pull request não abriu ({pr.Describe()}).");

            var url = pr.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .LastOrDefault(l => l.StartsWith("http")) ?? pr.Stdout.Trim();
            return request with { Status = ProjectStatus.PullRequest, Branch = branch, PrUrl = url, Summary = summary };
        }
        finally
        {
            // O branch fica (local e no GitHub); só a cópia de trabalho sai.
            var removed = await runner.RunAsync(options.GitCommand, ["worktree", "remove", "--force", worktree],
                repoPath, null, GitTimeout, CancellationToken.None);
            if (!removed.Ok) logger.LogWarning("Não consegui remover a cópia {Path}: {Error}", worktree, removed.Describe());
        }
    }

    /// <summary>
    /// Pasta do repositório: a configurada em Agent:Repos, ou (na nuvem) um clone de
    /// Agent:GitHubRepos feito na primeira vez, com o GH_TOKEN.
    /// </summary>
    private async Task<string> RepoPathAsync(string alias, CancellationToken ct)
    {
        if (options.Repos.TryGetValue(alias, out var local) && Directory.Exists(local))
            return local;
        if (!options.GitHubRepos.TryGetValue(alias, out var slug))
            throw new AgentException($"Repositório '{alias}' não está configurado (Agent:Repos ou Agent:GitHubRepos).");

        await SetupGitAuthAsync(ct);
        var path = Path.GetFullPath(Path.Combine(Workspace, "repos", alias));
        if (!Directory.Exists(Path.Combine(path, ".git")))
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            logger.LogInformation("Clonando {Slug} em {Path}", slug, path);
            var clone = await runner.RunAsync(options.GhCommand, ["repo", "clone", slug, path], Workspace, null, GitTimeout, ct);
            if (!clone.Ok)
                throw new AgentException($"Não consegui clonar {slug} ({clone.Describe()}). Confira o GH_TOKEN.");
        }
        return path;
    }

    /// <summary>Faz o git usar o login do gh (GH_TOKEN) pra clonar e dar push.</summary>
    private async Task SetupGitAuthAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Workspace);
        var setup = await runner.RunAsync(options.GhCommand, ["auth", "setup-git"], Workspace, null, GitTimeout, ct);
        if (!setup.Ok)
            throw new AgentException($"O gh não está logado no GitHub ({setup.Describe()}). Confira o GH_TOKEN.");
    }

    private async Task<ProjectRequest> RunNewProjectAsync(ProjectRequest request, CancellationToken ct)
    {
        var folder = Path.GetFullPath(Path.Combine(Workspace, "novos", request.Id));
        Directory.CreateDirectory(folder);
        await Git(folder, ["init", "-q", "-b", "main"], ct);
        var summary = await RunClaudeAsync(request, folder, ct);
        await CommitAllAsync(folder, request, ct);
        if (!options.PublishNewProjects)
            return request with { Status = ProjectStatus.LocalReady, LocalPath = folder, Summary = summary };

        // Na nuvem a pasta some: o projeto vira um repositório PRIVADO no GitHub do dono.
        await SetupGitAuthAsync(ct);
        var name = RepoName(request);
        var created = await runner.RunAsync(options.GhCommand,
            ["repo", "create", name, "--private", "--source", folder, "--push",
             "--description", $"Criado pelo Pimpolho: {request.Title}"],
            folder, null, GitTimeout, ct);
        if (!created.Ok)
            throw new AgentException($"O projeto ficou pronto, mas não consegui criar o repositório {name} ({created.Describe()}).");
        var url = created.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.StartsWith("http")) ?? name;
        return request with { Status = ProjectStatus.Published, LocalPath = folder, RepoUrl = url, Summary = summary };
    }

    /// <summary>Nome de repositório a partir do título: "Site da Padaria!" -> "site-da-padaria-ab12".</summary>
    public static string RepoName(ProjectRequest request)
    {
        var normalized = request.Title.Normalize(System.Text.NormalizationForm.FormD);
        var chars = normalized
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        var slug = System.Text.RegularExpressions.Regex.Replace(new string(chars.ToArray()), "-+", "-").Trim('-');
        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        if (slug.Length == 0) slug = "projeto";
        var suffix = new string(request.Id.Where(char.IsAsciiLetterOrDigit).ToArray());
        return $"{slug}-{(suffix.Length > 4 ? suffix[^4..] : suffix)}".ToLowerInvariant();
    }

    private async Task<string> RunClaudeAsync(ProjectRequest request, string workDir, CancellationToken ct)
    {
        var args = new List<string>
        {
            "-p",
            "--output-format", "json",
            "--permission-mode", "acceptEdits",
            "--allowedTools", options.AllowedTools,
            "--max-turns", options.MaxTurns.ToString(),
        };
        if (!string.IsNullOrWhiteSpace(options.Model)) args.AddRange(["--model", options.Model]);

        logger.LogInformation("Claude Code começou o pedido {Id} em {Dir}", request.Id, workDir);
        var result = await runner.RunAsync(options.ClaudeCommand, args, workDir, Prompt(request),
            TimeSpan.FromMinutes(options.TimeoutMinutes), ct);
        if (!result.Ok)
            throw new AgentException($"O Claude Code não terminou ({result.Describe()}).");
        return ParseSummary(result.Stdout);
    }

    private async Task CommitAllAsync(string dir, ProjectRequest request, CancellationToken ct)
    {
        var status = await Git(dir, ["status", "--porcelain"], ct);
        if (string.IsNullOrWhiteSpace(status.Stdout))
            throw new AgentException("O Claude Code terminou sem mudar nenhum arquivo.");
        await Git(dir, ["add", "-A"], ct);
        await Git(dir, ["-c", "user.name=Pimpolho", "-c", "user.email=pimpolho@localhost",
            "commit", "-q", "-m", $"Pimpolho: {request.Title}\n\n{request.Description}"], ct);
    }

    private async Task<string> DefaultBranchAsync(string repo, CancellationToken ct)
    {
        var head = await runner.RunAsync(options.GitCommand, ["symbolic-ref", "--short", "refs/remotes/origin/HEAD"],
            repo, null, GitTimeout, ct);
        if (head.Ok && head.Stdout.Trim().Length > 0) return head.Stdout.Trim();
        foreach (var candidate in new[] { "origin/main", "origin/master" })
        {
            var exists = await runner.RunAsync(options.GitCommand, ["rev-parse", "--verify", "-q", candidate],
                repo, null, GitTimeout, ct);
            if (exists.Ok) return candidate;
        }
        throw new AgentException("Não achei o branch principal do repositório (origin/main ou origin/master).");
    }

    private async Task<CommandResult> Git(string dir, IReadOnlyList<string> args, CancellationToken ct)
    {
        var result = await runner.RunAsync(options.GitCommand, args, dir, null, GitTimeout, ct);
        if (!result.Ok)
            throw new AgentException($"git {args[0]} falhou ({result.Describe()}).");
        return result;
    }

    private string Workspace => string.IsNullOrWhiteSpace(options.WorkspaceDir)
        ? Path.Combine("data", "agente")
        : options.WorkspaceDir;

    public static string Prompt(ProjectRequest request) => $"""
        Você é o agente de código do Pimpolho. O dono dele pediu isto por conversa:

        Título: {request.Title}
        Pedido: {request.Description}

        Regras:
        - Trabalhe só dentro desta pasta. Ela é uma cópia isolada, num branch só deste pedido.
        - Faça a menor mudança que atende o pedido, no estilo que o projeto já usa.
        - Se o projeto tem testes ou build, rode e deixe passando.
        - Não faça commit nem push: o agente faz isso depois, e o resultado vira um pull request.
        - Não mexa em segredos, chaves, arquivos .env nem em configuração de deploy.
        - Se a pasta tiver um CLAUDE.md, siga as regras dele (o do Pimpolho diz onde fica cada coisa e o que não mexer).
        - Se o pedido estiver ambíguo, escolha o caminho mais simples e diga qual foi.
        - No fim, responda só com um resumo curto em português: o que mudou e como testar.
          Esse resumo vai na descrição do pull request.
        """;

    private static string PrBody(ProjectRequest request, string summary) => $"""
        Pedido feito ao Pimpolho por conversa:

        > {request.Description.ReplaceLineEndings("\n> ")}

        ## O que o agente fez

        {summary}

        ---
        Gerado pelo agente de código do Pimpolho (Claude Code). Revise antes de fazer o merge.
        """;

    /// <summary>Pega o campo "result" da saída JSON do Claude Code; se não for JSON, usa o texto.</summary>
    public static string ParseSummary(string stdout)
    {
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String)
                return result.GetString()!.Trim();
        }
        catch (JsonException)
        {
        }
        var text = stdout.Trim();
        return text.Length > 4000 ? text[..4000] : text;
    }
}

public sealed class AgentException(string message) : Exception(message);
