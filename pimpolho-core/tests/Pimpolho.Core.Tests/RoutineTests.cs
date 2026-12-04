using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

public class RoutineTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private RoutineStore Store() => new(Path.Combine(_dir.Path, "rotinas.json"));

    private static Routine Vagas(string days = "todos", DateTime? lastRun = null) => new()
    {
        Name = "vagas", Time = "08:00", Days = days, Request = "vagas de dev .NET remoto", LastRun = lastRun,
    };

    [Fact]
    public void IsDue_respeita_horario_dias_e_ultima_vez()
    {
        var segunda = new DateTime(2026, 12, 7, 8, 10, 0);
        Assert.True(RoutineStore.IsDue(Vagas(), segunda));
        Assert.False(RoutineStore.IsDue(Vagas(), segunda.AddMinutes(-20)));          // antes do horário
        Assert.False(RoutineStore.IsDue(Vagas(), segunda.AddHours(5)));              // atrasou demais: espera amanhã
        Assert.False(RoutineStore.IsDue(Vagas(lastRun: segunda.AddMinutes(-5)), segunda)); // já rodou hoje
        Assert.True(RoutineStore.IsDue(Vagas(lastRun: segunda.AddDays(-1)), segunda));
        Assert.False(RoutineStore.IsDue(Vagas("fim-de-semana"), segunda));
        Assert.True(RoutineStore.IsDue(Vagas("seg-sex"), segunda));
        Assert.False(RoutineStore.IsDue(Vagas("seg-sex"), new DateTime(2026, 12, 6, 8, 10, 0))); // domingo
    }

    [Fact]
    public void Store_cria_troca_valida_e_apaga()
    {
        var store = Store();
        Assert.Null(store.Upsert(Vagas()));
        Assert.Null(store.Upsert(Vagas() with { Name = "VAGAS", Time = "9:30" }));
        Assert.Single(store.All());
        Assert.Equal("9:30", store.All()[0].Time);
        Assert.NotNull(store.Upsert(Vagas() with { Time = "25:00" }));
        Assert.NotNull(store.Upsert(Vagas() with { Days = "terça" }));
        Assert.True(store.Remove("vagas"));
        Assert.Empty(store.All());
    }

    [Fact]
    public async Task Ferramentas_de_rotina_pedem_confirmacao()
    {
        var store = Store();
        var catalog = ToolCatalog.CreateDefault(new ProjectQueue(Path.Combine(_dir.Path, "p")), null, store);
        var executor = new ToolExecutor(catalog);
        var input = new Dictionary<string, JsonElement>
        {
            ["nome"] = JsonSerializer.SerializeToElement("vagas"),
            ["horario"] = JsonSerializer.SerializeToElement("08:00"),
            ["dias"] = JsonSerializer.SerializeToElement("seg-sex"),
            ["pedido"] = JsonSerializer.SerializeToElement("vagas de dev .NET"),
        };

        var refused = await executor.ExecuteAsync("criar_rotina", input, new RecordingSink(approve: false), default);
        Assert.Empty(store.All());

        var sink = new RecordingSink();
        await executor.ExecuteAsync("criar_rotina", input, sink, default);
        Assert.Single(store.All());

        var list = await executor.ExecuteAsync("ver_rotinas", new Dictionary<string, JsonElement>(), sink, default);
        Assert.Contains("vagas", list.Text);
    }

    [Fact]
    public async Task Runner_roda_a_rotina_e_guarda_o_aviso_quando_o_app_esta_fechado()
    {
        var store = Store();
        store.Upsert(Vagas());
        var runner = new ScriptedRunner("""
            {"type":"result","is_error":false,"result":"","session_id":"s1",
             "structured_output":{"fala":"Achei 3 vagas boas!","titulo":"Vagas de hoje","texto":"- Vaga 1 https://x"}}
            """);
        var notices = new NoticeBoard(Path.Combine(_dir.Path, "avisos"), new SessionHub());
        var options = new PimpolhoOptions { DataDir = _dir.Path };
        var routineRunner = new RoutineRunner(store, options, runner, new MemoryStore(Path.Combine(_dir.Path, "m.json")),
            notices, NullLogger<RoutineRunner>.Instance);

        var now = new DateTime(2026, 12, 7, 8, 1, 0);
        Assert.Equal(1, await routineRunner.RunDueAsync(now, default));
        Assert.Equal(0, await routineRunner.RunDueAsync(now.AddMinutes(1), default)); // não repete
        Assert.Contains("<rotina nome=\"vagas\">vagas de dev .NET remoto</rotina>", runner.Stdin.Single());
        Assert.Equal(1, notices.PendingCount);

        var sent = new List<(string Name, JsonObject Args)>();
        await notices.FlushAsync((name, args) => { sent.Add((name, args)); return Task.CompletedTask; }, default);
        Assert.Contains(sent, s => s.Name == "falar" && s.Args["texto"]!.ToString() == "Achei 3 vagas boas!");
        Assert.Contains(sent, s => s.Name == "mostrar_painel" && s.Args["texto"]!.ToString().Contains("https://x"));
        Assert.Equal(0, notices.PendingCount);
    }

    [Fact]
    public async Task Runner_avisa_quando_a_rotina_falha()
    {
        var store = Store();
        store.Upsert(Vagas());
        var runner = new ScriptedRunner("""{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}""");
        var notices = new NoticeBoard(Path.Combine(_dir.Path, "avisos"), new SessionHub());
        var routineRunner = new RoutineRunner(store, new PimpolhoOptions { DataDir = _dir.Path }, runner,
            new MemoryStore(Path.Combine(_dir.Path, "m.json")), notices, NullLogger<RoutineRunner>.Instance);

        await routineRunner.RunDueAsync(new DateTime(2026, 12, 7, 8, 1, 0), default);

        var sent = new List<(string Name, JsonObject Args)>();
        await notices.FlushAsync((name, args) => { sent.Add((name, args)); return Task.CompletedTask; }, default);
        Assert.Contains(sent, s => s.Name == "mostrar_painel" && s.Args["texto"]!.ToString().Contains("setup-token"));
    }

    [Fact]
    public void Schema_da_assinatura_so_tem_rotinas_quando_ligadas()
    {
        Assert.Null(SubscriptionMind.BuildSchema([])["properties"]!["rotina_nova"]);
        Assert.NotNull(SubscriptionMind.BuildSchema([], routines: true)["properties"]!["rotina_nova"]);
        Assert.Contains("rotina_nova", SubscriptionPrompt.Build("", false, routines: true));
    }

    private sealed class ScriptedRunner(string stdout) : ICommandRunner
    {
        public List<string> Stdin { get; } = [];

        public Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
            string? stdin, TimeSpan timeout, CancellationToken ct)
        {
            Stdin.Add(stdin ?? "");
            return Task.FromResult(new CommandResult(0, stdout, ""));
        }
    }
}
