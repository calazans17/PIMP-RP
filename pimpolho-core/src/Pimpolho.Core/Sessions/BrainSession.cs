using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Sessions;

/// <summary>
/// Uma conexão do Godot. Lê mensagens o tempo todo (pra confirmação poder
/// chegar no meio de um turno), processa uma mensagem do usuário por vez e
/// manda as ações de volta. É o IActionSink do cérebro.
/// </summary>
public sealed class BrainSession(
    WebSocket socket, IBrain brain, PimpolhoOptions options, ILogger logger,
    ISpeechToText? stt = null, SpeechOptions? speech = null, ITextToSpeech? tts = null, Timings? timings = null,
    MemoryStore? memory = null, IStreamingSpeechToText? streaming = null, Diagnostico.LogRecente? log = null)
    : IActionSink
{
    /// <summary>Falas chegando em pedaços (audio_stream), pelo id da fala.</summary>
    private readonly ConcurrentDictionary<string, AudioStream> _streams = new();

    /// <summary>30 s de voz a 16 kHz em base64 cabem com folga.</summary>
    public const int MaxMessageBytes = 4 * 1024 * 1024;

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _turnLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingConfirms = new();
    private bool _authenticated = string.IsNullOrEmpty(options.Token);
    private string? _currentReplyTo;

    public async Task RunAsync(CancellationToken ct)
    {
        // audio_stream funciona mesmo sem a Azure (junta os pedaços e transcreve no fim).
        await SendAsync(OutboundMessage.Welcome(brain.Name, stt?.Status ?? "desligado",
            stt is not null ? ["audio_stream"] : null), ct);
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
                    // O servidor pode ter perdido a memória (disco apagado ao reiniciar): o app devolve a cópia dele.
                    if (memory?.Restore(msg.Backup) == true)
                        logger.LogInformation("Memória restaurada da cópia do app ({Facts} fatos, {Turns} trocas)",
                            memory.Facts.Count, memory.Recent.Count);
                    break;

                case "user_message" or "audio_message" or "audio_stream" when !_authenticated:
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

                case "audio_message":
                    running.RemoveAll(t => t.IsCompleted);
                    running.Add(RunAudioTurnAsync(msg, ct));
                    break;

                case "audio_stream":
                    var finished = HandleStream(msg, ct);
                    if (finished is not null)
                    {
                        running.RemoveAll(t => t.IsCompleted);
                        running.Add(finished);
                    }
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
        foreach (var stream in _streams.Values) stream.Dispose();
        try { await Task.WhenAll(running); } catch (Exception) { /* conexão caiu no meio do turno */ }
    }

    private Task RunTurnAsync(InboundMessage msg, CancellationToken ct) => RunExclusiveAsync(msg, async () =>
    {
        if (log is not null && msg.Text!.TrimStart().StartsWith("/logs", StringComparison.OrdinalIgnoreCase))
        {
            // "/logs alexa": o log do servidor na tela do celular, sem abrir o terminal da VM.
            // Só chega aqui quem já entrou com a senha do app.
            var filtro = msg.Text.TrimStart()[5..].Trim();
            var linhas = log.Ultimas(40, filtro == "" ? null : filtro);
            await SendActionAsync("mostrar_painel", new JsonObject
            {
                ["titulo"] = filtro == "" ? "Log do servidor" : $"Log do servidor: {filtro}",
                ["texto"] = linhas.Count == 0 ? "Nada no log com isso ainda." : string.Join("\n", linhas),
            }, ct);
            await SendAsync(OutboundMessage.Done(msg.Id), ct);
            return;
        }
        await brain.HandleAsync(new BrainTurn(msg.Text!, msg.Status), this, ct);
        await SendAsync(OutboundMessage.Done(msg.Id), ct);
    }, ct);

    /// <summary>Voz: transcreve, devolve o texto pro Godot mostrar e segue como uma mensagem normal.</summary>
    private static readonly string[] CallReplies = ["Oi! Pode falar.", "Opa, tô aqui!", "Hm? Fala!", "Oi oi! Diz aí."];

    private Task RunAudioTurnAsync(InboundMessage msg, CancellationToken ct) => RunExclusiveAsync(msg, async () =>
    {
        if (stt is null || !stt.Ready)
        {
            await SendAsync(OutboundMessage.Error(msg.Id, $"Voz indisponível ({stt?.Status ?? "desligado"})."), ct);
            await SendAsync(OutboundMessage.Done(msg.Id), ct);
            return;
        }

        float[] samples;
        try
        {
            var pcm = Convert.FromBase64String(msg.Audio ?? "");
            samples = AudioConvert.Pcm16ToWhisper(pcm, msg.SampleRate ?? 0, msg.Channels ?? 1);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            await SendAsync(OutboundMessage.Error(msg.Id, "Áudio inválido."), ct);
            await SendAsync(OutboundMessage.Done(msg.Id), ct);
            return;
        }

        var maxSamples = (speech?.MaxSeconds ?? 30) * AudioConvert.WhisperRate;
        if (samples.Length > maxSamples) samples = samples[..maxSamples];

        var listening = System.Diagnostics.Stopwatch.StartNew();
        var text = samples.Length < AudioConvert.WhisperRate / 4 ? "" : await stt.TranscribeAsync(samples, ct);
        timings?.Record("ouvir", listening.ElapsedMilliseconds);
        await HandleHeardAsync(msg, text, samples, ct);
    }, ct);

    /// <summary>
    /// audio_stream: "inicio" abre o reconhecimento em tempo real (texto parcial vai pro app
    /// mostrar na tela), "pedaco" alimenta, "fim" fecha e segue como uma fala normal,
    /// "cancelar" (era barulho curto) descarta. Devolve o turno quando a fala termina.
    /// </summary>
    private Task? HandleStream(InboundMessage msg, CancellationToken ct)
    {
        var id = msg.Id ?? "";
        switch (msg.Fase)
        {
            case "inicio":
                if (_streams.TryRemove(id, out var old)) old.Dispose();
                var stream = new AudioStream(msg.Escuta);
                if (streaming is { Ready: true })
                {
                    try
                    {
                        stream.Recognition = streaming.Start(text =>
                            _ = SafeSendAsync(OutboundMessage.PartialTranscript(id, text)));
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning("Escuta em tempo real não abriu ({Error}); transcrevo no fim", ex.Message);
                    }
                }
                _streams[id] = stream;
                return null;

            case "pedaco":
                if (!_streams.TryGetValue(id, out var current)) return null;
                byte[] pcm;
                try { pcm = Convert.FromBase64String(msg.Audio ?? ""); }
                catch (FormatException) { return null; }
                var max = (speech?.MaxSeconds ?? 30) * AudioConvert.WhisperRate * 2;
                if (current.Buffer.Length + pcm.Length > max) return null;  // passou do limite: o resto não entra
                current.Buffer.Write(pcm);
                try { current.Recognition?.Push(pcm); }
                catch (Exception ex)
                {
                    logger.LogWarning("Escuta em tempo real falhou no meio ({Error}); transcrevo no fim", ex.Message);
                    current.Recognition?.Dispose();
                    current.Recognition = null;
                }
                return null;

            case "fim":
                if (!_streams.TryRemove(id, out var done)) return null;
                return RunStreamTurnAsync(msg with { Escuta = msg.Escuta ?? done.Escuta }, done, ct);

            case "cancelar":
                if (_streams.TryRemove(id, out var cancelled)) cancelled.Dispose();
                return null;

            default:
                return null;
        }
    }

    private Task RunStreamTurnAsync(InboundMessage msg, AudioStream stream, CancellationToken ct) => RunExclusiveAsync(msg, async () =>
    {
        using var _ = stream;
        var pcm = stream.Buffer.ToArray();
        var samples = AudioConvert.Pcm16ToWhisper(pcm, AudioConvert.WhisperRate, 1);
        var listening = System.Diagnostics.Stopwatch.StartNew();
        string? text = null;
        if (stream.Recognition is not null)
        {
            try { text = await stream.Recognition.FinishAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning("Escuta em tempo real não fechou ({Error}); transcrevendo o áudio inteiro", ex.Message);
            }
        }
        if (text is null)
        {
            if (stt is null || !stt.Ready)
            {
                await SendAsync(OutboundMessage.Error(msg.Id, $"Voz indisponível ({stt?.Status ?? "desligado"})."), ct);
                await SendAsync(OutboundMessage.Done(msg.Id), ct);
                return;
            }
            text = samples.Length < AudioConvert.WhisperRate / 4 ? "" : await stt.TranscribeAsync(samples, ct);
        }
        timings?.Record("ouvir", listening.ElapsedMilliseconds);
        await HandleHeardAsync(msg, text, samples, ct);
    }, ct);

    private sealed class AudioStream(string? escuta) : IDisposable
    {
        public string? Escuta { get; } = escuta;
        public MemoryStream Buffer { get; } = new();
        public IStreamingRecognition? Recognition { get; set; }

        public void Dispose()
        {
            Recognition?.Dispose();
            Buffer.Dispose();
        }
    }

    /// <summary>Depois de transcrever: decide se era pro Pimpolho e responde.</summary>
    private async Task HandleHeardAsync(InboundMessage msg, string text, float[] samples, CancellationToken ct)
    {
        // Modo ouvinte: fala que não era pra ele (sem o nome) ou barulho é ignorada em silêncio.
        var ignore = msg.Escuta is "palavra" or "conversa"
            && (WakeWord.IsNoise(text) || (msg.Escuta == "palavra" && !WakeWord.Contains(text)));
        // O que ele entendeu fica no log da VM (só lá): é o jeito de saber por que não acordou.
        logger.LogInformation("Ouvi ({Mode}, {Seconds:0.0} s, pico {Peak:0.00}): \"{Text}\"{Ignored}",
            msg.Escuta ?? "botão", samples.Length / (double)AudioConvert.WhisperRate, Peak(samples), text,
            ignore ? " -> ignorado" : "");
        if (ignore)
        {
            await SendAsync(OutboundMessage.Transcript(msg.Id, text, ignored: true), ct);
            await SendAsync(OutboundMessage.Done(msg.Id), ct);
            return;
        }
        await SendAsync(OutboundMessage.Transcript(msg.Id, text), ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            await SendActionAsync("falar", new JsonObject { ["texto"] = "Não entendi. Fala de novo?" }, ct);
        }
        else if (msg.Escuta is not null && WakeWord.OnlyName(text))
        {
            // Só chamou: responde na hora (sem gastar o cérebro) e o app abre a conversa.
            await SendActionAsync("falar", new JsonObject
            {
                ["texto"] = CallReplies[Random.Shared.Next(CallReplies.Length)],
            }, ct);
        }
        else
        {
            await brain.HandleAsync(new BrainTurn(text, msg.Status), this, ct);
        }
        await SendAsync(OutboundMessage.Done(msg.Id), ct);
    }

    private static float Peak(float[] samples)
    {
        var peak = 0f;
        foreach (var x in samples) peak = Math.Max(peak, Math.Abs(x));
        return peak;
    }

    private async Task RunExclusiveAsync(InboundMessage msg, Func<Task> work, CancellationToken ct)
    {
        await _turnLock.WaitAsync(ct);
        try
        {
            _currentReplyTo = msg.Id;
            await work();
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
        SendWithVoiceAsync(_currentReplyTo, name, args, ct);

    /// <summary>Ação que não responde a nenhuma mensagem (ex: aviso do agente de código).</summary>
    public Task SendSpontaneousActionAsync(string name, JsonObject args, CancellationToken ct) =>
        _authenticated ? SendWithVoiceAsync(null, name, args, ct) : Task.CompletedTask;

    /// <summary>
    /// "falar" sai NA HORA (balão, emoção e o resto não esperam) marcado com voz=servidor;
    /// o áudio da voz (Piper) vem logo depois em uma ou mais ações "voz_audio" (uma por
    /// pedaço da fala). Se a voz falhar, a "voz_audio" vem sem áudio e fica só o balão.
    /// </summary>
    private async Task SendWithVoiceAsync(string? replyTo, string name, JsonObject args, CancellationToken ct)
    {
        if (name != "falar" || tts is not { Ready: true } || args["texto"]?.ToString() is not { Length: > 0 } text)
        {
            await SendAsync(OutboundMessage.Action(replyTo, name, args), ct);
            return;
        }
        // Risada vira som de robô no app; a voz fala só o resto.
        var laugh = Laugh.Has(text);
        var chunks = VoiceChunks.Split(laugh ? Laugh.Strip(text) : text);
        var marked = (JsonObject)args.DeepClone();
        marked["voz"] = "servidor";
        if (laugh) marked["risada"] = true;
        // Só risada ("hahaha!"): um pedaço vazio, pro app não ficar esperando áudio.
        if (chunks.Count == 0) chunks.Add("");
        marked["partes"] = chunks.Count;  // o app segue "falando" até o último pedaço
        await SendAsync(OutboundMessage.Action(replyTo, name, marked), ct);

        // Em fila: cada fala espera a anterior, pra os áudios chegarem na ordem.
        Task previous;
        lock (_voiceLock) previous = _voiceChain;
        var next = Task.Run(async () =>
        {
            try { await previous; } catch (Exception) { }
            // Um "voz_audio" por pedaço: a 1ª frase já toca enquanto o resto é gerado.
            foreach (var chunk in chunks)
            {
                var voice = new JsonObject { ["texto"] = chunk };
                try
                {
                    if (chunk.Length == 0) { await SafeSendAsync(OutboundMessage.Action(replyTo, "voz_audio", voice)); continue; }
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var wav = await tts.SynthesizeAsync(chunk, CancellationToken.None);  // o Piper tem limite próprio (20 s)
                    timings?.Record("voz", clock.ElapsedMilliseconds);
                    if (wav is not null) voice["audio"] = Convert.ToBase64String(wav);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Voz falhou");
                }
                await SafeSendAsync(OutboundMessage.Action(replyTo, "voz_audio", voice));
            }
        }, CancellationToken.None);
        lock (_voiceLock) _voiceChain = next;
    }

    private readonly object _voiceLock = new();
    private Task _voiceChain = Task.CompletedTask;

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
        var buffer = new byte[64 * 1024];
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
            if (ms.Length > MaxMessageBytes) return null; // grande demais: derruba a conexão
            if (result.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
}
