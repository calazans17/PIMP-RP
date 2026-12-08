using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Agent;

namespace Pimpolho.Core.Brain;

/// <summary>Um Claude Code aberto, conversando por stdin/stdout em JSON (uma linha por mensagem).</summary>
public interface IClaudeProcess : IDisposable
{
    bool IsAlive { get; }

    /// <summary>
    /// Manda uma mensagem do usuário e espera o "result" dela (a linha final do turno).
    /// Se o processo morrer ou passar do tempo, devolve um result com is_error = true.
    /// </summary>
    Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct);

    /// <summary>
    /// Igual, mas vai entregando em <paramref name="onAnswer"/> os pedaços do JSON da resposta
    /// (o StructuredOutput) enquanto ele é escrito: dá pra começar a falar antes do fim do turno.
    /// </summary>
    Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct, Action<string> onAnswer) =>
        SendAsync(text, timeout, ct);
}

public interface IClaudeProcessFactory
{
    IClaudeProcess Start(string command, IReadOnlyList<string> args, string workDir,
        IReadOnlyDictionary<string, string>? env = null);
}

public sealed class ClaudeProcessFactory(ILoggerFactory loggers) : IClaudeProcessFactory
{
    public IClaudeProcess Start(string command, IReadOnlyList<string> args, string workDir,
        IReadOnlyDictionary<string, string>? env = null) =>
        new ClaudeProcess(command, args, workDir, loggers.CreateLogger<ClaudeProcess>(), env);
}

/// <summary>
/// `claude -p --input-format stream-json --output-format stream-json`: o Claude
/// Code fica aberto entre as mensagens, então cada resposta não paga mais o
/// tempo de abrir o programa (o que mais pesa numa máquina fraca).
/// </summary>
public sealed class ClaudeProcess : IClaudeProcess
{
    private readonly Process _process;
    private readonly ILogger _logger;
    private readonly StringBuilder _stderr = new();
    private readonly object _gate = new();
    private TaskCompletionSource<JsonObject>? _pending;
    private Action<string>? _onAnswer;
    private int? _answerBlock;  // índice do bloco StructuredOutput no turno atual

    public ClaudeProcess(string command, IReadOnlyList<string> args, string workDir, ILogger logger,
        IReadOnlyDictionary<string, string>? env = null)
    {
        _logger = logger;
        var (file, prefix) = ProcessRunner.Resolve(command);
        var psi = new ProcessStartInfo(file)
        {
            WorkingDirectory = workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in prefix) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null)
            foreach (var (key, value) in env) psi.Environment[key] = value;

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_stderr)
            {
                _stderr.AppendLine(e.Data);
                if (_stderr.Length > 4000) _stderr.Remove(0, _stderr.Length - 4000);
            }
        };
        _process.Exited += (_, _) => Fail("o Claude Code fechou");
        _process.Start();
        _process.BeginErrorReadLine();
        _ = Task.Run(ReadLoopAsync);
    }

    public bool IsAlive
    {
        get
        {
            try { return !_process.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct) =>
        SendAsync(text, timeout, ct, null);

    public async Task<JsonObject> SendAsync(string text, TimeSpan timeout, CancellationToken ct, Action<string>? onAnswer)
    {
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_pending is not null) return Error("já existe uma mensagem esperando resposta");
            _pending = tcs;
            _onAnswer = onAnswer;
            _answerBlock = null;
        }
        if (!IsAlive)
        {
            Fail("o Claude Code não está rodando");
            return await tcs.Task;
        }

        var line = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = text },
        }.ToJsonString();
        try
        {
            await _process.StandardInput.WriteLineAsync(line.AsMemory(), ct);
            await _process.StandardInput.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Fail("não consegui escrever pro Claude Code: " + ex.Message);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        await using (timeoutCts.Token.Register(() =>
        {
            if (ct.IsCancellationRequested) Fail("cancelado");
            else
            {
                Fail($"passou do tempo limite ({timeout.TotalSeconds:F0} s)");
                Kill();  // um turno travado deixa o processo num estado ruim: recomeça
            }
        }))
        {
            return await tcs.Task;
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync() is { } line)
            {
                if (line.Length == 0 || line[0] != '{') continue;
                JsonObject? msg;
                try { msg = JsonNode.Parse(line) as JsonObject; }
                catch (JsonException) { continue; }
                var type = msg?["type"]?.GetValue<string>();
                if (type == "stream_event")
                {
                    ForwardAnswer(msg!["event"] as JsonObject);
                    continue;
                }
                if (type != "result") continue;

                TaskCompletionSource<JsonObject>? pending;
                lock (_gate)
                {
                    pending = _pending;
                    _pending = null;
                    _onAnswer = null;
                }
                pending?.TrySetResult(msg);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Leitura do Claude Code parou");
        }
        Fail("o Claude Code fechou");
    }

    /// <summary>
    /// Com --include-partial-messages, a resposta chega em pedaços: um content_block_start do
    /// tool_use "StructuredOutput" e depois input_json_delta com o JSON parcial. Outros blocos
    /// (texto, ferramentas de e-mail) não interessam.
    /// </summary>
    private void ForwardAnswer(JsonObject? ev)
    {
        if (ev is null) return;
        Action<string>? onAnswer;
        lock (_gate) onAnswer = _onAnswer;
        if (onAnswer is null) return;
        var index = ev["index"] is JsonValue iv && iv.TryGetValue<int>(out var i) ? i : -1;
        switch (ev["type"]?.GetValue<string>())
        {
            case "content_block_start":
                if (ev["content_block"]?["name"]?.GetValue<string>() == "StructuredOutput")
                    lock (_gate) _answerBlock = index;
                break;
            case "content_block_delta":
                int? block;
                lock (_gate) block = _answerBlock;
                if (block != index || ev["delta"] is not JsonObject delta) return;
                if (delta["type"]?.GetValue<string>() != "input_json_delta") return;
                if (delta["partial_json"] is JsonValue pv && pv.TryGetValue<string>(out var part) && part.Length > 0)
                {
                    try { onAnswer(part); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Pedaço da resposta não foi tratado"); }
                }
                break;
        }
    }

    private void Fail(string reason)
    {
        TaskCompletionSource<JsonObject>? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
            _onAnswer = null;
        }
        if (pending is null) return;
        string stderr;
        lock (_stderr) stderr = _stderr.ToString().Trim();
        pending.TrySetResult(Error(stderr.Length > 0 ? $"{reason}: {stderr}" : reason));
    }

    private static JsonObject Error(string text) => new()
    {
        ["type"] = "result",
        ["is_error"] = true,
        ["result"] = text,
    };

    private void Kill()
    {
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        try { _process.StandardInput.Close(); } catch (Exception) { }
        Kill();
        _process.Dispose();
    }
}
