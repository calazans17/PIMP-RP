using System.Text.Json.Nodes;

namespace Pimpolho.Core.Brain;

/// <summary>
/// Cérebro de reserva, sem IA: usado quando não há credencial da API, quando
/// o teto de gasto do dia acabou, ou pra testar o Godot sem gastar nada.
/// Entende umas poucas palavras-chave e passa pelo mesmo portão (ToolExecutor).
/// </summary>
public sealed class OfflineBrain(ToolExecutor executor) : IBrain
{
    public string Name => "offline";

    public void Reset() { }

    public async Task HandleAsync(BrainTurn turn, IActionSink sink, CancellationToken ct)
    {
        var text = turn.Text.ToLowerInvariant();
        var sleeping = string.Equals(turn.Status?.State, "sleeping", StringComparison.OrdinalIgnoreCase);

        if (sleeping && !text.Contains("dorm"))
            await Call("fazer_acao", new() { ["acao"] = "acordar" });

        if (text.Contains("dorm"))
        {
            await Call("falar", new() { ["texto"] = "Tá bom, vou tirar um cochilo." });
            await Call("fazer_acao", new() { ["acao"] = "dormir" });
        }
        else if (text.Contains("brinc"))
        {
            await Call("mostrar_emocao", new() { ["emocao"] = "feliz" });
            await Call("falar", new() { ["texto"] = "Oba, brinquedo!" });
            await Call("fazer_acao", new() { ["acao"] = "brincar" });
        }
        else if (text.Contains("projeto") || text.Contains("desenvolv"))
        {
            await Call("falar", new() { ["texto"] = "Vou anotar esse pedido, só confirma pra mim na tela." });
            await Call("pedir_projeto", new() { ["titulo"] = Truncate(turn.Text, 80), ["descricao"] = Truncate(turn.Text, 2000) });
        }
        else if (text.Contains("oi") || text.Contains("olá") || text.Contains("ola"))
        {
            await Call("mostrar_emocao", new() { ["emocao"] = "feliz" });
            await Call("falar", new() { ["texto"] = "Oi! Tô no modo offline, sem meu cérebro de verdade, mas tô aqui." });
        }
        else
        {
            await Call("mostrar_emocao", new() { ["emocao"] = "confuso" });
            await Call("falar", new() { ["texto"] = "Hmm, no modo offline eu só entendo oi, dormir, brincar e projeto." });
        }

        async Task Call(string tool, JsonObject args)
        {
            var input = args.ToDictionary(kv => kv.Key, kv => System.Text.Json.JsonSerializer.SerializeToElement(kv.Value));
            await executor.ExecuteAsync(tool, input, sink, ct);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed class OfflineBrainFactory(ToolExecutor executor) : IBrainFactory
{
    public string Name => "offline";

    public IBrain Create() => new OfflineBrain(executor);
}
