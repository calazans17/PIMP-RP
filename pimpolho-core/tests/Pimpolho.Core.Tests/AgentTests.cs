using System.Text.Json.Nodes;
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>
/// Agente de código com git DE VERDADE (repositório "GitHub" falso numa pasta)
/// e scripts no lugar do Claude Code e do gh. Só Linux/macOS (scripts bash).
/// </summary>
public class AgentTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _origin;
    private readonly string _repo;
    private readonly string _log;

    public AgentTests()
    {
        _origin = Path.Combine(_dir.Path, "origin.git");
        _repo = Path.Combine(_dir.Path, "meu-repo");
        _log = Path.Combine(_dir.Path, "log.txt");
        if (OperatingSystem.IsWindows()) return;

        Run(_dir.Path, "git", "init", "-q", "--bare", "-b", "main", _origin);
        Run(_dir.Path, "git", "clone", "-q", _origin, _repo);
        File.WriteAllText(Path.Combine(_repo, "README.md"), "# demo\n");
        Run(_repo, "git", "add", "-A");
        Run(_repo, "git", "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "inicio");
        Run(_repo, "git", "push", "-q", "origin", "main");
        Run(_repo, "git", "remote", "set-head", "origin", "main");
    }

    public void Dispose() => _dir.Dispose();

    private static string Run(string cwd, string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"{file} {string.Join(' ', args)}: {error}");
        return output;
    }

    /// <summary>Cria um "programa" bash falso.</summary>
    private string Stub(string name, string body)
    {
        var path = Path.Combine(_dir.Path, name);
        File.WriteAllText(path, "#!/usr/bin/env bash\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private string ClaudeThatWritesAFile() => Stub("claude", $$"""
        echo "claude $*" >> "{{_log}}"
        cat > PROMPT.log
        echo "ola" > hello.txt
        mv PROMPT.log "{{_dir.Path}}/prompt.txt"
        echo '{"type":"result","result":"Criei hello.txt. Teste: abra o arquivo."}'
        """);

    private string FakeGh() => Stub("gh", $$"""
        echo "gh $*" >> "{{_log}}"
        echo "Creating pull request..."
        echo "https://github.com/exemplo/meu-repo/pull/7"
        """);

    private ProjectAgent Agent(string claude, string gh) => new(new AgentOptions
    {
        ClaudeCommand = claude,
        GhCommand = gh,
        WorkspaceDir = Path.Combine(_dir.Path, "ws"),
        Repos = new() { ["meu-repo"] = _repo },
    }, new ProcessRunner(), NullLogger<ProjectAgent>.Instance);

    private static ProjectRequest Request(string? repo) => new()
    {
        Id = "20261204-120000-ola", Title = "Arquivo de olá", Description = "Cria um hello.txt", Repo = repo,
    };

    [Fact]
    public async Task Repo_conhecido_vira_pull_request_sem_tocar_na_sua_pasta()
    {
        if (OperatingSystem.IsWindows()) return;

        var done = await Agent(ClaudeThatWritesAFile(), FakeGh()).RunAsync(Request("meu-repo"), default);

        Assert.Equal(ProjectStatus.PullRequest, done.Status);
        Assert.Equal("https://github.com/exemplo/meu-repo/pull/7", done.PrUrl);
        Assert.Equal("Criei hello.txt. Teste: abra o arquivo.", done.Summary);
        Assert.Equal("pimpolho/20261204-120000-ola", done.Branch);

        // O branch chegou no "GitHub" com o arquivo novo...
        Assert.Equal("ola\n", Run(_origin, "git", "show", "pimpolho/20261204-120000-ola:hello.txt"));
        // ...o main de lá não mudou, nem a sua pasta de trabalho.
        Assert.Throws<InvalidOperationException>(() => Run(_origin, "git", "show", "main:hello.txt"));
        Assert.False(File.Exists(Path.Combine(_repo, "hello.txt")));
        // A cópia isolada foi removida.
        Assert.False(Directory.Exists(Path.Combine(_dir.Path, "ws", "copias", "20261204-120000-ola")));

        var log = File.ReadAllText(_log);
        Assert.Contains("--permission-mode acceptEdits", log);
        Assert.Contains("--allowedTools", log);
        Assert.Contains("--base main", log);
        Assert.Contains("Cria um hello.txt", File.ReadAllText(Path.Combine(_dir.Path, "prompt.txt")));
    }

    [Fact]
    public async Task Sem_mudanca_falha_e_nao_envia_nada()
    {
        if (OperatingSystem.IsWindows()) return;
        var lazy = Stub("claude-preguicoso", """cat > /dev/null; echo '{"result":"nada"}'""");

        var done = await Agent(lazy, FakeGh()).RunAsync(Request("meu-repo"), default);

        Assert.Equal(ProjectStatus.Failed, done.Status);
        Assert.Contains("sem mudar nenhum arquivo", done.Error);
        Assert.DoesNotContain("pimpolho/", Run(_origin, "git", "branch", "--list"));
        Assert.False(File.Exists(_log) && File.ReadAllText(_log).Contains("gh pr"));
    }

    [Fact]
    public async Task Claude_com_erro_vira_falha_legivel()
    {
        if (OperatingSystem.IsWindows()) return;
        var broken = Stub("claude-quebrado", "cat > /dev/null; echo 'sem login' >&2; exit 3");

        var done = await Agent(broken, FakeGh()).RunAsync(Request("meu-repo"), default);

        Assert.Equal(ProjectStatus.Failed, done.Status);
        Assert.Contains("sem login", done.Error);
    }

    [Fact]
    public async Task Repo_desconhecido_falha_sem_rodar_nada()
    {
        if (OperatingSystem.IsWindows()) return;
        var done = await Agent(ClaudeThatWritesAFile(), FakeGh()).RunAsync(Request("repo-que-nao-existe"), default);
        Assert.Equal(ProjectStatus.Failed, done.Status);
        Assert.False(File.Exists(_log));
    }

    /// <summary>gh falso de nuvem: setup-git ok, "clona" do origin local, abre PR e cria repo.</summary>
    private string CloudGh() => Stub("gh-nuvem", $$"""
        echo "gh $*" >> "{{_log}}"
        case "$1 $2" in
          "auth setup-git") exit 0 ;;
          "repo clone") git clone -q "{{_origin}}" "$4" && git -C "$4" remote set-head origin main ;;
          "pr create") echo "https://github.com/dono/pimpolho/pull/9" ;;
          "repo create") echo "https://github.com/dono/$3" ;;
          *) echo "comando inesperado: $*" >&2; exit 1 ;;
        esac
        """);

    private ProjectAgent CloudAgent(string claude, string gh) => new(new AgentOptions
    {
        ClaudeCommand = claude,
        GhCommand = gh,
        WorkspaceDir = Path.Combine(_dir.Path, "ws-nuvem"),
        GitHubRepos = new() { ["pimpolho"] = "dono/pimpolho" },
        PublishNewProjects = true,
    }, new ProcessRunner(), NullLogger<ProjectAgent>.Instance);

    [Fact]
    public async Task Na_nuvem_clona_o_repo_do_github_sozinho_e_abre_pr()
    {
        if (OperatingSystem.IsWindows()) return;

        var done = await CloudAgent(ClaudeThatWritesAFile(), CloudGh()).RunAsync(Request("pimpolho"), default);

        Assert.Equal(ProjectStatus.PullRequest, done.Status);
        Assert.Equal("https://github.com/dono/pimpolho/pull/9", done.PrUrl);
        Assert.Equal("ola\n", Run(_origin, "git", "show", "pimpolho/20261204-120000-ola:hello.txt"));
        var log = File.ReadAllText(_log);
        Assert.Contains("gh auth setup-git", log);
        Assert.Contains("gh repo clone dono/pimpolho", log);

        // Segundo pedido: reaproveita o clone (não clona de novo).
        File.WriteAllText(_log, "");
        var again = await CloudAgent(ClaudeThatWritesAFile(), CloudGh())
            .RunAsync(Request("pimpolho") with { Id = "20261204-130000-de-novo" }, default);
        Assert.Equal(ProjectStatus.PullRequest, again.Status);
        Assert.DoesNotContain("repo clone", File.ReadAllText(_log));
    }

    [Fact]
    public async Task Na_nuvem_projeto_novo_vira_repositorio_privado()
    {
        if (OperatingSystem.IsWindows()) return;

        var done = await CloudAgent(ClaudeThatWritesAFile(), CloudGh()).RunAsync(Request(null), default);

        Assert.Equal(ProjectStatus.Published, done.Status);
        Assert.Equal("https://github.com/dono/arquivo-de-ola-0ola", done.RepoUrl);
        Assert.Contains("gh repo create arquivo-de-ola-0ola --private --source", File.ReadAllText(_log));
    }

    [Fact]
    public void Nome_de_repositorio_sem_acento_nem_simbolo()
    {
        var name = ProjectAgent.RepoName(new ProjectRequest { Id = "20261204-1200-xyz9", Title = "Site da Padaria São João!", Description = "" });
        Assert.Equal("site-da-padaria-sao-joao-xyz9", name);
    }

    [Fact]
    public async Task Projeto_novo_fica_numa_pasta_com_commit()
    {
        if (OperatingSystem.IsWindows()) return;

        var done = await Agent(ClaudeThatWritesAFile(), FakeGh()).RunAsync(Request(null), default);

        Assert.Equal(ProjectStatus.LocalReady, done.Status);
        Assert.True(File.Exists(Path.Combine(done.LocalPath!, "hello.txt")));
        Assert.Contains("Pimpolho: Arquivo de olá", Run(done.LocalPath!, "git", "log", "--oneline"));
    }

    [Fact]
    public async Task Worker_pega_o_proximo_da_fila_e_atualiza_o_status()
    {
        if (OperatingSystem.IsWindows()) return;
        var queue = new ProjectQueue(Path.Combine(_dir.Path, "projetos"));
        await queue.EnqueueAsync("Arquivo de olá", "Cria um hello.txt", default, "meu-repo");
        var options = new AgentOptions { Enabled = true };
        var hub = new SessionHub();
        var notices = new NoticeBoard(Path.Combine(_dir.Path, "avisos"), hub);
        var worker = new AgentWorker(options, queue, Agent(ClaudeThatWritesAFile(), FakeGh()), hub, notices,
            NullLogger<AgentWorker>.Instance);

        Assert.True(await worker.ProcessNextAsync(default));
        Assert.False(await worker.ProcessNextAsync(default)); // fila vazia

        var saved = Assert.Single(await queue.ListAsync(default));
        Assert.Equal(ProjectStatus.PullRequest, saved.Status);
        Assert.Equal("https://github.com/exemplo/meu-repo/pull/7", saved.PrUrl);

        // Sem app aberto: o aviso ficou guardado e sai quando alguém conectar.
        Assert.Equal(1, notices.PendingCount);
        var sent = new List<(string, JsonObject)>();
        await notices.FlushAsync((name, args) => { sent.Add((name, args)); return Task.CompletedTask; }, default);
        Assert.Equal(["falar", "mostrar_painel", "alerta"], sent.Select(x => x.Item1).ToArray());
        Assert.Contains("pull/7", sent[1].Item2["texto"]!.GetValue<string>());
        // O mesmo aviso vira um item do painel de alertas, do tipo pull request.
        Assert.Equal("pr", sent[2].Item2["tipo"]!.GetValue<string>());
        Assert.Contains("pull/7", sent[2].Item2["texto"]!.GetValue<string>());
        Assert.Equal(0, notices.PendingCount);
    }

    [Fact]
    public void Resumo_vem_do_json_ou_do_texto()
    {
        Assert.Equal("feito", ProjectAgent.ParseSummary("""{"result":"feito","total_cost_usd":0.1}"""));
        Assert.Equal("texto solto", ProjectAgent.ParseSummary("texto solto\n"));
    }

    [Fact]
    public void Pedir_projeto_oferece_os_repositorios_configurados()
    {
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(_dir.Path), ["portfolio", "pimpolho"]);
        var schema = catalog.Find("pedir_projeto")!.Schema.ToJsonString();
        Assert.Contains("portfolio", schema);
        Assert.Contains("novo", schema);

        var semRepos = ToolCatalog.CreateDefault(new ProjectQueue(_dir.Path)).Find("pedir_projeto")!.Schema.ToJsonString();
        Assert.DoesNotContain("repositorio", semRepos);
    }
}
