using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Safety;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Tests;

public class ToolExecutorTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ProjectQueue _queue;
    private readonly ToolExecutor _executor;

    public ToolExecutorTests()
    {
        _queue = new ProjectQueue(Path.Combine(_dir.Path, "projetos"));
        _executor = new ToolExecutor(ToolCatalog.CreateDefault(_queue));
    }

    public void Dispose() => _dir.Dispose();

    private static Dictionary<string, JsonElement> Input(object o) =>
        JsonSerializer.SerializeToElement(o).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

    [Fact]
    public async Task Verde_vira_acao_pro_godot()
    {
        var sink = new RecordingSink();
        var outcome = await _executor.ExecuteAsync("falar", Input(new { texto = "Oi!" }), sink, default);

        Assert.False(outcome.IsError);
        var (name, args) = Assert.Single(sink.Actions);
        Assert.Equal("falar", name);
        Assert.Equal("Oi!", args["texto"]!.GetValue<string>());
        Assert.Empty(sink.Confirmations);
    }

    [Theory]
    [InlineData("mostrar_emocao", """{"emocao":"furioso"}""")]          // fora do enum
    [InlineData("mostrar_emocao", """{"emocao":"feliz","segundos":99}""")] // acima do máximo
    [InlineData("falar", """{}""")]                                        // falta campo
    [InlineData("falar", """{"texto":"oi","rm":"-rf"}""")]                 // campo extra
    [InlineData("ir_ate", """{"lugar":3}""")]                              // tipo errado
    public async Task Argumento_invalido_nao_vira_acao(string tool, string json)
    {
        var sink = new RecordingSink();
        var input = JsonDocument.Parse(json).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

        var outcome = await _executor.ExecuteAsync(tool, input, sink, default);

        Assert.True(outcome.IsError);
        Assert.Empty(sink.Actions);
    }

    [Fact]
    public async Task Texto_longo_demais_e_barrado()
    {
        var sink = new RecordingSink();
        var outcome = await _executor.ExecuteAsync("falar", Input(new { texto = new string('a', 301) }), sink, default);
        Assert.True(outcome.IsError);
        Assert.Empty(sink.Actions);
    }

    [Fact]
    public async Task Ferramenta_desconhecida_e_recusada()
    {
        var outcome = await _executor.ExecuteAsync("apagar_tudo", Input(new { }), new RecordingSink(), default);
        Assert.True(outcome.IsError);
    }

    [Fact]
    public async Task Amarelo_confirmado_registra_projeto()
    {
        var sink = new RecordingSink(approve: true);
        var outcome = await _executor.ExecuteAsync("pedir_projeto",
            Input(new { titulo = "Site da Débora", descricao = "Uma página nova no portfólio" }), sink, default);

        Assert.False(outcome.IsError);
        Assert.Single(sink.Confirmations);
        var file = Assert.Single(Directory.GetFiles(_queue.Directory, "*.json"));
        Assert.Contains("site-da-debora", Path.GetFileName(file));
        var saved = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("aguardando_agente", saved["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Amarelo_recusado_nao_faz_nada()
    {
        var sink = new RecordingSink(approve: false);
        var outcome = await _executor.ExecuteAsync("pedir_projeto",
            Input(new { titulo = "x", descricao = "y" }), sink, default);

        Assert.True(outcome.IsError);
        Assert.Single(sink.Confirmations);
        Assert.False(Directory.Exists(_queue.Directory) && Directory.GetFiles(_queue.Directory).Length > 0);
    }

    [Fact]
    public async Task Vermelho_nunca_executa_nem_com_confirmacao()
    {
        var ran = false;
        var catalog = new ToolCatalog(
        [
            new ToolDefinition("formatar_disco", "perigo", ToolLevel.Vermelho,
                ToolCatalog.Schema(new JsonObject()), (_, _, _) => { ran = true; return Task.FromResult("feito"); }),
        ]);
        var sink = new RecordingSink(approve: true);

        var outcome = await new ToolExecutor(catalog).ExecuteAsync("formatar_disco", Input(new { }), sink, default);

        Assert.True(outcome.IsError);
        Assert.False(ran);
        Assert.Empty(sink.Confirmations);
    }

    [Fact]
    public void Schema_da_api_tira_limites_que_o_strict_nao_aceita()
    {
        var catalog = ToolCatalog.CreateDefault(_queue);
        foreach (var tool in catalog.All)
        {
            var api = ApiSchema.Strip(tool.Schema);
            var text = api.ToJsonString();
            Assert.DoesNotContain("maxLength", text);
            Assert.DoesNotContain("minimum", text);
            Assert.False(api["additionalProperties"]!.GetValue<bool>());
            // O original continua com os limites, pro nosso validador.
            Assert.Equal(tool.Schema["properties"]!.AsObject().Count, api["properties"]!.AsObject().Count);
        }
        Assert.Contains("maxLength", catalog.Find("falar")!.Schema.ToJsonString());
    }
}
