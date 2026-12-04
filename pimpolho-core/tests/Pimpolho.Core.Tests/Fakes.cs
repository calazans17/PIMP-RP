using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Pimpolho.Core.Brain;

namespace Pimpolho.Core.Tests;

/// <summary>Anota tudo que o cérebro mandou pro "Godot".</summary>
public sealed class RecordingSink(bool approve = true) : IActionSink
{
    public List<(string Name, JsonObject Args)> Actions { get; } = [];
    public List<(string Title, string Summary)> Confirmations { get; } = [];

    public Task SendActionAsync(string name, JsonObject args, CancellationToken ct)
    {
        Actions.Add((name, args));
        return Task.CompletedTask;
    }

    public Task<bool> RequestConfirmationAsync(string title, string summary, CancellationToken ct)
    {
        Confirmations.Add((title, summary));
        return Task.FromResult(approve);
    }
}

/// <summary>Finge ser a API do Claude: devolve respostas prontas, em ordem, e guarda as requisições.</summary>
public sealed class ScriptedApi(params string[] responses) : HttpMessageHandler
{
    private readonly ConcurrentQueue<string> _responses = new(responses);
    public List<(HttpRequestMessage Request, JsonObject Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request, JsonNode.Parse(body)!.AsObject()));
        if (!_responses.TryDequeue(out var next))
            throw new InvalidOperationException("A API fake ficou sem respostas.");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(next, Encoding.UTF8, "application/json"),
        };
    }

    public static string Message(string stopReason, params JsonObject[] content) => new JsonObject
    {
        ["id"] = "msg_" + Guid.NewGuid().ToString("N")[..8],
        ["type"] = "message",
        ["role"] = "assistant",
        ["model"] = "claude-opus-5-5",
        ["content"] = new JsonArray(content.Select(c => (JsonNode)c).ToArray()),
        ["stop_reason"] = stopReason,
        ["stop_sequence"] = null,
        ["stop_details"] = stopReason == "refusal"
            ? new JsonObject { ["type"] = "refusal", ["category"] = "cyber", ["explanation"] = "teste" }
            : null,
        ["container"] = null,
        ["context_management"] = null,
        ["usage"] = new JsonObject
        {
            ["input_tokens"] = 1000,
            ["output_tokens"] = 200,
            ["cache_read_input_tokens"] = 0,
            ["cache_creation_input_tokens"] = 0,
        },
    }.ToJsonString();

    public static JsonObject ToolUse(string id, string name, JsonObject input) => new()
    {
        ["type"] = "tool_use", ["id"] = id, ["name"] = name, ["input"] = input,
    };

    public static JsonObject Thinking(string signature) => new()
    {
        ["type"] = "thinking", ["thinking"] = "", ["signature"] = signature,
    };

    public static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text };
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pimpolho-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}
