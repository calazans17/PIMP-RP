using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;

namespace Pimpolho.Core.Sessions;

/// <summary>
/// Uma conexão do Godot. Lê mensagens o tempo todo (pra confirmação poder
/// chegar no meio de um turno), processa uma mensagem do usuário por vez e
/// manda as ações de volta. É o IActionSink do cérebro.
/// </summary>
public sealed class BrainSession(WebSocket socket, IBrain brain, PimpolhoOptions options, ILogger logger) : IActionSink
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _turnLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingConfirms = new();
    private bool _authenticated = string.IsNullOrEmpty(options.Token);
    private string? _currentReplyTo;

    public async Task RunAsync(CancellationToken ct)
    {
        await SendAsync(OutboundMessage.Welcome(brain.Name), ct);
        var running = new List<Task>();

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var text = await ReceiveTextAsync(ct);
            if (text is null) break;

            InboundMessage? msg;
            try
            {
                msg = JsonSerializer.Deserialize<InboundMessage>(text, Json.Options);
            }
            catch (JsonException)
            {
                await SendAsync(OutboundMessage.Error(null, "JSON inválido."), ct);
                continue;
            }
            if (msg is null) continue;

            switch (msg.Type)
            {
                case "hello":
                    if (!string.IsNullOrEmpty(options.Token) && msg.Token != options.Token)
                    {
                        await SendAsync(OutboundMessage.Error(null, "Token inválido."), ct);
                        await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "token", ct);
                        return;
                    }
                    _authenticated = true;
                    break;

                case "user_message" when !_authenticated:
                    await SendAsync(OutboundMessage.Error(msg.Id, "Mande o hello com o token primeiro."), ct);
                    break;

                case "user_message":
                    if (string.IsNullOrWhiteSpace(msg.Text))
                    {
                        await SendAsync(OutboundMessage.Error(msg.Id, "Mensagem vazia."), ct);
                        break;
                    }
                    running.RemoveAll(t => t.IsCompleted);
                    running.Add(RunTurnAsync(msg, ct));
                    break;

                case "confirm":
                    if (msg.RequestId is not null && _pendingConfirms.TryRemove(msg.RequestId, out var pending))
                        pending.TrySetResult(msg.Approved == true);
                    break;

                case "reset":
                    brain.Reset();
                    break;

                default:
                    await SendAsync(OutboundMessage.Error(msg.Id, $"Tipo desconhecido: {msg.Type}"), ct);
                    break;
            }
        }

        foreach (var pending in _pendingConfirms.Values) pending.TrySetResult(false);
        try { await Task.WhenAll(running); } catch (Exception) { /* conexão caiu no meio do turno */ }
    }

    private async Task RunTurnAsync(InboundMessage msg, CancellationToken ct)
    {
        await _turnLock.WaitAsync(ct);
        try
        {
            _currentReplyTo = msg.Id;
            await brain.HandleAsync(new BrainTurn(msg.Text!, msg.Status), this, ct);
            await SendAsync(OutboundMessage.Done(msg.Id), ct);
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro no turno {Id}", msg.Id);
            await SafeSendAsync(OutboundMessage.Error(msg.Id, "Erro interno no cérebro."));
            await SafeSendAsync(OutboundMessage.Done(msg.Id));
        }
        finally
        {
            _currentReplyTo = null;
            _turnLock.Release();
        }
    }

    public Task SendActionAsync(string name, JsonObject args, CancellationToken ct) =>
        SendAsync(OutboundMessage.Action(_currentReplyTo, name, args), ct);

    /// <summary>Ação que não responde a nenhuma mensagem (ex: aviso do agente de código).</summary>
    public Task SendSpontaneousActionAsync(string name, JsonObject args, CancellationToken ct) =>
        _authenticated ? SendAsync(OutboundMessage.Action(null, name, args), ct) : Task.CompletedTask;

    public async Task<bool> RequestConfirmationAsync(string title, string summary, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingConfirms[id] = tcs;
        await SendAsync(OutboundMessage.ConfirmRequest(_currentReplyTo, id, title, summary), ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.ConfirmTimeoutSeconds));
        await using var _ = timeout.Token.Register(() => tcs.TrySetResult(false));
        var approved = await tcs.Task;
        _pendingConfirms.TryRemove(id, out var _ignored);
        return approved;
    }

    private async Task SendAsync(OutboundMessage message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json.Options);
        await _sendLock.WaitAsync(ct);
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task SafeSendAsync(OutboundMessage message)
    {
        try { await SendAsync(message, CancellationToken.None); } catch (Exception) { }
    }

    private async Task<string?> ReceiveTextAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(buffer, ct);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
                return null;
            }
            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (socket.State == WebSocketState.CloseReceived)
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "tchau", CancellationToken.None);
                return null;
            }
            ms.Write(buffer, 0, result.Count);
            if (ms.Length > 64 * 1024) return null; // mensagem grande demais: derruba a conexão
            if (result.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
}
