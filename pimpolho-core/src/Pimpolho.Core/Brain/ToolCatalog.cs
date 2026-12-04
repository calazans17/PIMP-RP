using System.Text.Json.Nodes;
using Pimpolho.Core.Safety;
using Pimpolho.Core.Tasks;

namespace Pimpolho.Core.Brain;

/// <summary>Uma ferramenta que o cérebro pode usar: schema pro modelo + nível de segurança + o que fazer.</summary>
public sealed record ToolDefinition(
    string Name,
    string Description,
    ToolLevel Level,
    JsonObject Schema,
    Func<JsonObject, IActionSink, CancellationToken, Task<string>> Handler,
    string? ConfirmTitle = null);

/// <summary>
/// Vocabulário do Pimpolho: tudo que o Claude pode mandar ele fazer.
/// Pra adicionar uma ferramenta: um ToolDefinition novo aqui + o tratamento
/// do "action" correspondente no Godot (core/brain/brain_actions.gd).
/// </summary>
public sealed class ToolCatalog
{
    public static readonly string[] Emotions =
        ["normal", "feliz", "confuso", "orgulhoso", "irritado", "triste", "assustado", "sonolento", "focado", "erro"];

    public static readonly string[] Places = ["cama", "brinquedo", "centro", "esquerda", "direita"];

    public static readonly string[] Actions = ["dormir", "acordar", "brincar", "bocejar", "olhar_em_volta", "gesto"];

    private readonly Dictionary<string, ToolDefinition> _tools;

    public ToolCatalog(IEnumerable<ToolDefinition> tools)
    {
        _tools = tools.ToDictionary(t => t.Name);
    }

    public IReadOnlyCollection<ToolDefinition> All => _tools.Values;

    public ToolDefinition? Find(string name) => _tools.GetValueOrDefault(name);

    public static ToolCatalog CreateDefault(ProjectQueue projects) => new(
    [
        new ToolDefinition(
            "falar",
            "Fala em voz alta, num balão sobre o Pimpolho. Frases curtas e naturais (no máximo duas), " +
            "sem markdown, sem links, sem caminhos de arquivo, sem emojis. Conteúdo longo vai em mostrar_painel.",
            ToolLevel.Verde,
            Schema(new() { ["texto"] = Str(300, "O que ele fala.") }, "texto"),
            SendAction("falar")),

        new ToolDefinition(
            "mostrar_emocao",
            "Muda a expressão do rosto por alguns segundos e depois volta ao humor dele.",
            ToolLevel.Verde,
            Schema(new()
            {
                ["emocao"] = Enum(Emotions, "Expressão do rosto."),
                ["segundos"] = Num(1, 30, "Quanto tempo segura a expressão. Padrão: 4."),
            }, "emocao"),
            SendAction("mostrar_emocao")),

        new ToolDefinition(
            "ir_ate",
            "Anda (flutuando) até um lugar do quarto.",
            ToolLevel.Verde,
            Schema(new() { ["lugar"] = Enum(Places, "Destino.") }, "lugar"),
            SendAction("ir_ate")),

        new ToolDefinition(
            "fazer_acao",
            "Faz uma ação do corpo: dormir (vai pra cama), acordar, brincar (vai até o brinquedo), " +
            "bocejar, olhar_em_volta ou gesto.",
            ToolLevel.Verde,
            Schema(new() { ["acao"] = Enum(Actions, "Ação.") }, "acao"),
            SendAction("fazer_acao")),

        new ToolDefinition(
            "mostrar_painel",
            "Mostra um painel de texto na tela, pra conteúdo que não cabe numa fala curta (listas, explicações, passos).",
            ToolLevel.Verde,
            Schema(new()
            {
                ["titulo"] = Str(80, "Título do painel."),
                ["texto"] = Str(2000, "Conteúdo, em texto simples. Quebras de linha são permitidas."),
            }, "titulo", "texto"),
            SendAction("mostrar_painel")),

        new ToolDefinition(
            "pedir_projeto",
            "Registra um pedido de desenvolvimento (código, site, app, ajuste num projeto) para o agente de código no PC. " +
            "Use só quando o usuário pedir explicitamente pra construir ou mudar algo. O usuário confirma na tela antes; " +
            "o resultado sempre volta como um pull request que ele mesmo aprova.",
            ToolLevel.Amarelo,
            Schema(new()
            {
                ["titulo"] = Str(80, "Nome curto do pedido."),
                ["descricao"] = Str(2000, "O que construir ou mudar, com os detalhes que o usuário deu."),
            }, "titulo", "descricao"),
            async (args, sink, ct) =>
            {
                var id = await projects.EnqueueAsync(
                    args["titulo"]!.GetValue<string>(), args["descricao"]!.GetValue<string>(), ct);
                return $"Pedido {id} registrado na fila. O agente de código do PC ainda está sendo construído; " +
                       "avise que ficou anotado e que o resultado vai virar um pull request pra ele aprovar.";
            },
            ConfirmTitle: "Registrar pedido de projeto?"),
    ]);

    /// <summary>Handler padrão: repassa os argumentos pro Godot como um "action" com o mesmo nome.</summary>
    public static Func<JsonObject, IActionSink, CancellationToken, Task<string>> SendAction(string name) =>
        async (args, sink, ct) =>
        {
            await sink.SendActionAsync(name, args, ct);
            return "ok";
        };

    public static JsonObject Schema(JsonObject properties, params string[] required) => new()
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = new JsonArray(required.Select(r => (JsonNode)r!).ToArray()),
        ["additionalProperties"] = false,
    };

    public static JsonObject Str(int maxLength, string description) => new()
    {
        ["type"] = "string",
        ["description"] = description,
        ["maxLength"] = maxLength,
    };

    public static JsonObject Num(double min, double max, string description) => new()
    {
        ["type"] = "number",
        ["description"] = description,
        ["minimum"] = min,
        ["maximum"] = max,
    };

    public static JsonObject Enum(string[] values, string description) => new()
    {
        ["type"] = "string",
        ["description"] = description,
        ["enum"] = new JsonArray(values.Select(v => (JsonNode)v!).ToArray()),
    };
}
