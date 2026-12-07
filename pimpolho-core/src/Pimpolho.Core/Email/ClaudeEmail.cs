using System.Text.Json.Nodes;
using Pimpolho.Core.Agent;

namespace Pimpolho.Core.Email;

/// <summary>
/// E-mail pelo próprio Claude: o conector do Gmail que você ligou no claude.ai
/// aparece no Claude Code quando ele está logado com a sua conta (`claude` →
/// /login no servidor; o token do `claude setup-token` não carrega conectores).
///
/// Ler: o Claude Code da conversa tem só as ferramentas de leitura/rascunho.
/// Enviar: a conversa NUNCA tem a ferramenta de envio. Ela só propõe o e-mail;
/// você confirma na tela e aí um Claude Code separado, que só tem a ferramenta
/// de envio, manda exatamente aquele texto.
/// </summary>
public interface IEmailSender
{
    /// <summary>Envia e devolve a resposta do Claude; lança se não conseguiu.</summary>
    Task<string> SendAsync(string to, string subject, string body, CancellationToken ct);
}

public sealed class ClaudeEmailSender(PimpolhoOptions options, ICommandRunner runner) : IEmailSender
{
    public async Task<string> SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        var args = new List<string>
        {
            "-p", "--output-format", "json",
            "--tools", "",
            "--allowedTools", options.EmailSendTool,
            "--max-turns", "4",
            "--system-prompt", Prompt,
        };
        if (!string.IsNullOrWhiteSpace(options.SubscriptionModel)) args.AddRange(["--model", options.SubscriptionModel]);
        var dir = Path.GetFullPath(Path.Combine(options.DataDir, "email"));
        Directory.CreateDirectory(dir);

        var result = await runner.RunAsync(options.ClaudeCommand, args, dir, Message(to, subject, body),
            TimeSpan.FromMinutes(2), ct);
        JsonObject? root = null;
        try { root = JsonNode.Parse(result.Stdout) as JsonObject; }
        catch (System.Text.Json.JsonException) { }
        var text = root?["result"]?.ToString()?.Trim() ?? result.Describe();
        var isError = root is null || (root["is_error"] is JsonValue e && e.TryGetValue<bool>(out var err) && err);
        if (isError || !text.StartsWith("ENVIADO", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(text.Length > 300 ? text[..300] : text);
        return text;
    }

    public const string Prompt = """
        Você envia UM e-mail que o dono já leu e confirmou. Use a ferramenta de envio do Gmail uma vez,
        com destinatário, assunto e texto EXATAMENTE como estão em <email> (não mude nem complete nada).
        Depois responda só "ENVIADO". Se a ferramenta não existir ou der erro, responda "ERRO: " e o motivo.
        """;

    public static string Message(string to, string subject, string body) =>
        $"<email>\n<para>{to}</para>\n<assunto>{subject}</assunto>\n<texto>\n{body}\n</texto>\n</email>";
}
