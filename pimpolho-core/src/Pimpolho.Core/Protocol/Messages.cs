using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pimpolho.Core.Protocol;

/// <summary>
/// Protocolo JSON entre o Godot (rosto) e o Core (cérebro), por WebSocket em /ws.
/// Documentado em docs/protocolo.md. Toda mensagem tem um campo "type".
/// </summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };
}

/// <summary>Retrato do Pimpolho no momento em que o usuário falou com ele.</summary>
public sealed record PimpolhoStatus
{
    public string? State { get; init; }
    public string? Emotion { get; init; }
    public string? Mood { get; init; }
    public double? Energy { get; init; }
    public double? Curiosity { get; init; }
    public double? Social { get; init; }
    public string? Action { get; init; }
    public string? Target { get; init; }
    /// <summary>Versão do app (número do build) que está rodando no celular.</summary>
    public int? App { get; init; }
    /// <summary>Modo ouvinte ligado no app.</summary>
    public bool? Ouvinte { get; init; }
    /// <summary>Alarmes, timers e lembretes marcados no celular (texto curto, pro cérebro saber).</summary>
    public string? Alarmes { get; init; }
}

/// <summary>Mensagens Godot -> Core.</summary>
public sealed record InboundMessage
{
    public string Type { get; init; } = "";
    public string? Id { get; init; }
    public string? Text { get; init; }
    public string? Token { get; init; }
    public string? Client { get; init; }
    public PimpolhoStatus? Status { get; init; }
    public string? RequestId { get; init; }
    public bool? Approved { get; init; }

    /// <summary>audio_message: PCM 16 bits little-endian em base64.</summary>
    public string? Audio { get; init; }
    public int? SampleRate { get; init; }
    public int? Channels { get; init; }
    /// <summary>Modo ouvinte: "palavra" (só responde se ouvir "Pimpolho") ou "conversa" (já está conversando).</summary>
    public string? Escuta { get; init; }
    /// <summary>hello: a cópia da memória que o app guardou (ver MemoryStore.Backup).</summary>
    public System.Text.Json.Nodes.JsonObject? Backup { get; init; }
    /// <summary>audio_stream: "inicio", "pedaco", "fim" ou "cancelar".</summary>
    public string? Fase { get; init; }
}

/// <summary>Mensagens Core -> Godot.</summary>
public sealed record OutboundMessage
{
    public required string Type { get; init; }
    public string? ReplyTo { get; init; }
    public string? Name { get; init; }
    public JsonObject? Args { get; init; }
    public string? RequestId { get; init; }
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Message { get; init; }
    public string? Brain { get; init; }
    public string? Version { get; init; }
    public string? Stt { get; init; }
    public string? Text { get; init; }
    /// <summary>transcript do modo ouvinte que não era pro Pimpolho (sem o nome, ou barulho).</summary>
    public bool? Ignorado { get; init; }
    /// <summary>welcome: o que este Core sabe fazer além do básico (ex: "audio_stream").</summary>
    public string[]? Recursos { get; init; }

    public static OutboundMessage Welcome(string brain, string stt, string[]? features = null) =>
        new() { Type = "welcome", Brain = brain, Version = CoreInfo.Version, Stt = stt, Recursos = features };

    /// <summary>Escuta em tempo real: o texto até agora (vai sendo trocado até o transcript final).</summary>
    public static OutboundMessage PartialTranscript(string? replyTo, string text) =>
        new() { Type = "transcript_parcial", ReplyTo = replyTo, Text = text };

    public static OutboundMessage Transcript(string? replyTo, string text, bool ignored = false) =>
        new() { Type = "transcript", ReplyTo = replyTo, Text = text, Ignorado = ignored ? true : null };

    public static OutboundMessage Action(string? replyTo, string name, JsonObject args) =>
        new() { Type = "action", ReplyTo = replyTo, Name = name, Args = args };

    public static OutboundMessage ConfirmRequest(string? replyTo, string requestId, string title, string summary) =>
        new() { Type = "confirm_request", ReplyTo = replyTo, RequestId = requestId, Title = title, Summary = summary };

    public static OutboundMessage Done(string? replyTo) => new() { Type = "done", ReplyTo = replyTo };

    public static OutboundMessage Error(string? replyTo, string message) =>
        new() { Type = "error", ReplyTo = replyTo, Message = message };
}

public static class CoreInfo
{
    public const string Version = "0.9.0";

    /// <summary>Commit do código (o Render passa RENDER_GIT_COMMIT; no PC, PIMPOLHO_COMMIT).</summary>
    public static string Commit
    {
        get
        {
            var sha = Environment.GetEnvironmentVariable("RENDER_GIT_COMMIT")
                      ?? Environment.GetEnvironmentVariable("PIMPOLHO_COMMIT") ?? "";
            return sha.Length > 7 ? sha[..7] : sha;
        }
    }

    /// <summary>As últimas novidades (novidades.md), pro Pimpolho saber o que mudou nele.</summary>
    public static string News(int maxChars = 1500)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "novidades.md");
        if (!File.Exists(path)) return "";
        var text = File.ReadAllText(path).Trim();
        return text.Length > maxChars ? text[..maxChars] + "..." : text;
    }
}
