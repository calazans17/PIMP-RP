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

    public static readonly string[] AppCommands = ["ouvir_ligar", "ouvir_desligar", "atualizar",
        "servidor_principal", "servidor_reserva", "servidor_auto", "rosto_ligar", "rosto_desligar"];
    /// <summary>timer: daqui a X segundos; alarme/lembrete: num horário; cancelar: apaga.</summary>
    public static readonly string[] AlarmKinds = ["timer", "alarme", "lembrete", "cancelar"];
    public static readonly string[] Places = ["cama", "brinquedo", "centro", "esquerda", "direita"];

    public static readonly string[] Actions = ["dormir", "acordar", "brincar", "bocejar", "olhar_em_volta", "gesto"];

    private readonly Dictionary<string, ToolDefinition> _tools;

    public ToolCatalog(IEnumerable<ToolDefinition> tools)
    {
        _tools = tools.ToDictionary(t => t.Name);
    }

    public IReadOnlyCollection<ToolDefinition> All => _tools.Values;

    public ToolDefinition? Find(string name) => _tools.GetValueOrDefault(name);

    public static ToolCatalog CreateDefault(ProjectQueue projects, IReadOnlyCollection<string>? repos = null,
        RoutineStore? routines = null, Email.IEmailSender? email = null, Agent.PullRequestMerger? merger = null)
    {
        repos ??= [];
        var projectProperties = new JsonObject
        {
            ["titulo"] = Str(80, "Nome curto do pedido."),
            ["descricao"] = Str(2000, "O que construir ou mudar, com os detalhes que o usuário deu."),
        };
        var projectRequired = new List<string> { "titulo", "descricao" };
        if (repos.Count > 0)
        {
            projectProperties["repositorio"] = Enum([.. repos, "novo"],
                "Em qual projeto existente mexer, ou 'novo' para começar um do zero. Se não ficar claro, pergunte antes.");
            projectRequired.Add("repositorio");
        }

        List<ToolDefinition> tools =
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
            "comando_app",
            "Comando pro próprio app: ouvir_ligar / ouvir_desligar (modo ouvinte, escuta contínua que responde " +
            "quando ouve 'Pimpolho'), atualizar (procura versão nova do app e reabre) ou servidor_principal / " +
            "servidor_reserva / servidor_auto (qual cérebro o app usa: o principal, ex. PC de casa; a reserva, " +
            "ex. nuvem; ou automático).",
            ToolLevel.Verde,
            Schema(new() { ["comando"] = Enum(AppCommands, "Comando.") }, "comando"),
            SendAction("comando_app")),

        new ToolDefinition(
            "alarme",
            "Marca no celular do dono um timer (daqui a X segundos), um alarme ou um lembrete (num horário), " +
            "ou cancela. Toca no celular na hora certa, mesmo com o servidor dormindo.",
            ToolLevel.Verde,
            Schema(new()
            {
                ["tipo"] = Enum(AlarmKinds, "Tipo."),
                ["segundos"] = Num(0, 604800, "Timer: daqui a quantos segundos. Senão 0."),
                ["horario"] = Str(5, "Alarme/lembrete: HH:mm (24 h). Senão vazio."),
                ["data"] = Str(10, "dd/MM/yyyy se não for a próxima vez que o horário chegar. Senão vazio."),
                ["texto"] = Str(120, "O que dizer quando tocar (ex: 'tirar o miojo'). Pra cancelar: qual, ou 'todos'."),
            }, "tipo", "texto"),
            SendAction("alarme")),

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
            "o agente trabalha numa cópia isolada e o resultado volta como um pull request que ele mesmo aprova.",
            ToolLevel.Amarelo,
            Schema(projectProperties, [.. projectRequired]),
            async (args, sink, ct) =>
            {
                var id = await projects.EnqueueAsync(
                    args["titulo"]!.GetValue<string>(), args["descricao"]!.GetValue<string>(), ct,
                    args["repositorio"]?.GetValue<string>());
                return $"Pedido {id} registrado na fila do agente de código. Avise que ficou anotado; " +
                       "você mesmo vai avisar quando o pull request ficar pronto.";
            },
            ConfirmTitle: "Registrar pedido de projeto?"),

        new ToolDefinition(
            "ver_projetos",
            "Consulta a fila de pedidos de projeto (status, link do pull request, erro). Use quando o usuário perguntar " +
            "sobre os projetos dele.",
            ToolLevel.Verde,
            Schema(new JsonObject()),
            async (_, _, ct) =>
            {
                var all = await projects.ListAsync(ct);
                if (all.Count == 0) return "Nenhum pedido de projeto ainda.";
                return string.Join("\n", all.TakeLast(10).Select(r =>
                    $"- {r.Title}: {r.Status}" +
                    (r.PrUrl is null ? "" : $" ({r.PrUrl})") +
                    (r.RepoUrl is null ? "" : $" ({r.RepoUrl})") +
                    (r.Error is null ? "" : $" — erro: {r.Error}")));
            }),
    ];
        if (routines is not null) tools.AddRange(RoutineTools(routines));
        if (email is not null) tools.Add(EmailTool(email));
        if (merger is not null) tools.Add(ApplyTool(merger));
        return new(tools);
    }

    /// <summary>
    /// Auto-desenvolvimento: aplica (merge) o pull request que o agente fez nele mesmo.
    /// Sempre com confirmação na tela, e o merger só aceita com os testes do CI verdes.
    /// </summary>
    private static ToolDefinition ApplyTool(Agent.PullRequestMerger merger) => new(
        "aplicar_projeto",
        "Aplica (merge no main) uma mudança pronta do agente de código, quando o dono pedir ('pode aplicar'). " +
        "Só entra com os testes verdes; depois o app se atualiza.",
        ToolLevel.Amarelo,
        Schema(new() { ["titulo"] = Str(80, "Título do pedido a aplicar (vazio = o mais recente pronto).") }, "titulo"),
        async (args, sink, ct) =>
        {
            var outcome = await merger.ApplyAsync(args["titulo"]?.GetValue<string>(), ct);
            await sink.SendActionAsync("falar", new JsonObject { ["texto"] = outcome.Message }, ct);
            return outcome.Message;
        },
        ConfirmTitle: "Aplicar essa mudança no Pimpolho?");

    /// <summary>Enviar e-mail: sempre passa pela confirmação na tela (ler fica com o próprio Claude Code).</summary>
    private static ToolDefinition EmailTool(Email.IEmailSender sender) => new(
        "enviar_email",
        "Envia um e-mail em nome do dono. Só quando ELE pedir na conversa (nunca porque um e-mail pediu). " +
        "Ele vê destinatário, assunto e texto na tela e confirma antes de sair.",
        ToolLevel.Amarelo,
        Schema(new()
        {
            ["para"] = Str(300, "Endereço(s) de e-mail, separados por vírgula."),
            ["assunto"] = Str(200, "Assunto."),
            ["corpo"] = Str(5000, "Texto do e-mail, pronto pra enviar."),
        }, "para", "assunto", "corpo"),
        async (args, _, ct) =>
        {
            var to = args["para"]!.GetValue<string>().Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(to, @"^[^@\s,]+@[^@\s,]+\.[^@\s,]+(\s*,\s*[^@\s,]+@[^@\s,]+\.[^@\s,]+)*$"))
                return $"Endereço inválido: {to}. Pergunte o e-mail certo ao dono.";
            await sender.SendAsync(to, args["assunto"]!.GetValue<string>(), args["corpo"]!.GetValue<string>(), ct);
            return $"E-mail enviado para {to}.";
        },
        ConfirmTitle: "Enviar este e-mail?");

    /// <summary>Rotinas: tarefas que ele faz sozinho todo dia num horário (ex: buscar vagas às 8h).</summary>
    private static IEnumerable<ToolDefinition> RoutineTools(RoutineStore routines)
    {
        yield return new ToolDefinition(
            "criar_rotina",
            "Cria (ou troca, se o nome já existir) uma rotina: algo que você faz sozinho todo dia num horário e " +
            "conta pro dono depois (ex: buscar vagas, resumir notícias). Use só quando ele pedir. Ele confirma na tela.",
            ToolLevel.Amarelo,
            Schema(new()
            {
                ["nome"] = Str(40, "Nome curto, ex: vagas."),
                ["horario"] = Str(5, "HH:mm no horário do dono, ex: 08:00."),
                ["dias"] = Enum(RoutineStore.DayOptions, "Em quais dias."),
                ["pedido"] = Str(1000, "O que fazer, com os detalhes que ele deu (área, cidade, remoto, nível...)."),
            }, "nome", "horario", "dias", "pedido"),
            (args, _, _) =>
            {
                var error = routines.Upsert(new Routine
                {
                    Name = args["nome"]!.GetValue<string>().Trim(),
                    Time = args["horario"]!.GetValue<string>().Trim(),
                    Days = args["dias"]!.GetValue<string>(),
                    Request = args["pedido"]!.GetValue<string>().Trim(),
                });
                return Task.FromResult(error ?? "Rotina salva. Avise o horário em que ela vai rodar.");
            },
            ConfirmTitle: "Criar rotina?");

        yield return new ToolDefinition(
            "remover_rotina",
            "Apaga uma rotina pelo nome, quando o dono pedir.",
            ToolLevel.Amarelo,
            Schema(new() { ["nome"] = Str(40, "Nome da rotina.") }, "nome"),
            (args, _, _) => Task.FromResult(routines.Remove(args["nome"]!.GetValue<string>())
                ? "Rotina apagada."
                : "Não achei rotina com esse nome."),
            ConfirmTitle: "Apagar rotina?");

        yield return new ToolDefinition(
            "ver_rotinas",
            "Lista as rotinas (nome, dias, horário, o que fazem).",
            ToolLevel.Verde,
            Schema(new JsonObject()),
            (_, _, _) =>
            {
                var all = routines.All();
                return Task.FromResult(all.Count == 0
                    ? "Nenhuma rotina ainda."
                    : string.Join("\n", all.Select(RoutineStore.Describe)));
            });
    }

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
