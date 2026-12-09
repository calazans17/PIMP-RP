using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

/// <summary>Auto-desenvolvimento: aplicar (merge) o pull request que o agente fez nele mesmo.</summary>
public class MergerTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>gh falso: responde pr view com o JSON dado e registra os merges.</summary>
    private sealed class FakeGh(string view) : ICommandRunner
    {
        public List<string> Merges { get; } = [];

        public Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
            string? stdin, TimeSpan timeout, CancellationToken ct)
        {
            if (args[0] == "pr" && args[1] == "merge")
            {
                Merges.Add(args[2]);
                return Task.FromResult(new CommandResult(0, "", ""));
            }
            if (args.Contains("mergeCommit"))
                return Task.FromResult(new CommandResult(0, """{"mergeCommit":{"oid":"abc123"}}""", ""));
            return Task.FromResult(new CommandResult(0, view, ""));
        }
    }

    private static string View(string checks, string state = "OPEN", string branch = "pimpolho/x1",
        string file = "pimpolho-core/src/a.cs") =>
        $$"""{"state":"{{state}}","headRefName":"{{branch}}","statusCheckRollup":{{checks}},"files":[{"path":"{{file}}"}]}""";

    private const string Green = """[{"name":"core","status":"COMPLETED","conclusion":"SUCCESS"},{"name":"godot","status":"COMPLETED","conclusion":"SKIPPED"}]""";

    private (PullRequestMerger Merger, FakeGh Gh, ProjectQueue Queue) Create(string view)
    {
        var gh = new FakeGh(view);
        var queue = new ProjectQueue(Path.Combine(_dir.Path, "projetos"));
        var notices = new NoticeBoard(Path.Combine(_dir.Path, "avisos"), new SessionHub());
        return (new PullRequestMerger(new AgentOptions(), gh, queue, notices, NullLogger<PullRequestMerger>.Instance), gh, queue);
    }

    private static async Task<string> AddReady(ProjectQueue queue, string title)
    {
        var id = await queue.EnqueueAsync(title, "descrição", CancellationToken.None, "pimpolho");
        var request = (await queue.ListAsync(CancellationToken.None)).Single(r => r.Id == id);
        await queue.SaveAsync(request with { Status = ProjectStatus.PullRequest, PrUrl = $"https://github.com/x/y/pull/{id}" },
            CancellationToken.None);
        return id;
    }

    [Fact]
    public async Task Testes_verdes_aplica_e_marca_como_aplicado()
    {
        var (merger, gh, queue) = Create(View(Green));
        var id = await AddReady(queue, "Animação de dança");

        var outcome = await merger.ApplyAsync("dança", CancellationToken.None);

        Assert.True(outcome.Merged);
        Assert.Equal("abc123", outcome.Sha);
        Assert.False(outcome.AppChanged);
        Assert.Single(gh.Merges);
        Assert.Equal(ProjectStatus.Applied, (await queue.ListAsync(CancellationToken.None)).Single(r => r.Id == id).Status);
    }

    [Fact]
    public void Painel_de_alertas_recebe_so_as_pendencias_com_titulo_estado_e_link()
    {
        ProjectRequest Make(string title, string status, string? pr = null) =>
            new() { Id = title, Title = title, Description = "d", Status = status, PrUrl = pr };

        var args = NoticeBoard.PendingProjects([
            Make("Aberto", ProjectStatus.PullRequest, "https://github.com/x/y/pull/8"),
            Make("Rodando", ProjectStatus.Running),
            Make("Quebrou", ProjectStatus.Failed),
            Make("Aplicado", ProjectStatus.Applied, "https://github.com/x/y/pull/9"),
            Make("Na fila", ProjectStatus.Pending),
        ]);

        var itens = args["itens"]!.AsArray();
        Assert.Equal(3, itens.Count);
        Assert.Equal("Aberto", (string?)itens[0]!["titulo"]);
        Assert.Equal("pr_aberto", (string?)itens[0]!["estado"]);
        Assert.Equal("https://github.com/x/y/pull/8", (string?)itens[0]!["url"]);
        Assert.Equal("em_andamento", (string?)itens[1]!["estado"]);
        Assert.Equal("falhou", (string?)itens[2]!["estado"]);
    }

    [Theory]
    [InlineData("""[{"name":"core","status":"IN_PROGRESS","conclusion":""}]""", "rodando")]
    [InlineData("[]", "rodando")]
    [InlineData("""[{"name":"godot-headless","status":"COMPLETED","conclusion":"FAILURE"}]""", "falharam")]
    public async Task Sem_testes_verdes_nao_aplica(string checks, string why)
    {
        var (merger, gh, queue) = Create(View(checks));
        await AddReady(queue, "Algo");

        var outcome = await merger.ApplyAsync("", CancellationToken.None);

        Assert.False(outcome.Merged);
        Assert.Contains(why, outcome.Message);
        Assert.Empty(gh.Merges);
    }

    [Fact]
    public async Task So_aplica_pull_request_do_proprio_agente()
    {
        var (merger, gh, queue) = Create(View(Green, branch: "feature/alguem"));
        await AddReady(queue, "Algo");

        var outcome = await merger.ApplyAsync("", CancellationToken.None);

        Assert.False(outcome.Merged);
        Assert.Empty(gh.Merges);
    }

    [Fact]
    public async Task Sem_mudanca_pronta_avisa()
    {
        var (merger, gh, _) = Create(View(Green));
        var outcome = await merger.ApplyAsync("qualquer", CancellationToken.None);
        Assert.False(outcome.Merged);
        Assert.Empty(gh.Merges);
    }

    [Fact]
    public async Task Mudanca_no_app_avisa_que_vem_atualizacao()
    {
        var (merger, _, queue) = Create(View(Green, file: "pimpolho-app/ui/chat.gd"));
        await AddReady(queue, "Botão novo");
        var outcome = await merger.ApplyAsync("Botão novo", CancellationToken.None);
        Assert.True(outcome.AppChanged);
        Assert.Contains("versão nova", outcome.Message);
    }

    [Theory]
    [InlineData("MERGED", ProjectStatus.Applied)]
    [InlineData("CLOSED", ProjectStatus.Closed)]
    [InlineData("OPEN", ProjectStatus.PullRequest)]
    public async Task Pull_request_aplicado_ou_fechado_no_github_sai_do_painel(string state, string expected)
    {
        var (merger, gh, queue) = Create(View(Green, state: state));
        var id = await AddReady(queue, "Toggle de alertas");

        await merger.RefreshClosedAsync(CancellationToken.None);

        var all = await queue.ListAsync(CancellationToken.None);
        Assert.Equal(expected, all.Single(r => r.Id == id).Status);
        Assert.Equal(state == "OPEN" ? 1 : 0, NoticeBoard.PendingProjects(all)["itens"]!.AsArray().Count);
        Assert.Empty(gh.Merges);
    }

    [Fact]
    public async Task Pedir_pra_aplicar_um_ja_fechado_acerta_o_estado()
    {
        var (merger, gh, queue) = Create(View(Green, state: "CLOSED"));
        var id = await AddReady(queue, "Toggle de alertas");

        var outcome = await merger.ApplyAsync("toggle", CancellationToken.None);

        Assert.False(outcome.Merged);
        Assert.Empty(gh.Merges);
        Assert.Equal(ProjectStatus.Closed, (await queue.ListAsync(CancellationToken.None)).Single(r => r.Id == id).Status);
    }

    [Fact]
    public void Checks_le_status_antigo_e_novo()
    {
        using var doc = JsonDocument.Parse("""[{"context":"ci/x","state":"PENDING"},{"name":"a","status":"COMPLETED","conclusion":"SUCCESS"}]""");
        var (pending, failed) = PullRequestMerger.Checks(doc.RootElement);
        Assert.True(pending);
        Assert.Empty(failed);
    }
}
