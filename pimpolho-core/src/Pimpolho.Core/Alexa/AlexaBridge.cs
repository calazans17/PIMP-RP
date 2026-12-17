using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Alexa;

/// <summary>
/// Pimpolho pela Echo: "Alexa, abre o Pimpolho" e a conversa segue com o mesmo cérebro
/// (memória, assinatura, rotinas). Tudo vira só voz: o que era painel ou animação no app
/// não existe aqui. A Alexa corta a resposta em 8 s; se o cérebro demorar mais, a resposta
/// fica guardada e sai no próximo "e aí?".
/// </summary>
public sealed class AlexaBridge(
    IBrainFactory brains,
    AlexaOptions options,
    ILogger<AlexaBridge> logger,
    AlexaAudio? audio = null,
    Func<string, CancellationToken, Task<byte[]?>>? voz = null,
    Func<HttpRequestMessage, Task<HttpResponseMessage>>? enviar = null)
{
    /// <summary>Depois disso sem resposta, ele solta um "hmm, deixa eu ver" enquanto pensa.</summary>
    public static readonly TimeSpan EsperaHmm = TimeSpan.FromSeconds(1.2);

    /// <summary>O que ele fala enquanto pensa (com a voz dele, já gerada no "abre o Pimpolho").</summary>
    public static readonly IReadOnlyList<string> Hmms = ["Hmm, deixa eu ver...", "Opa, pera aí...", "Hmm..."];
    private int _hmm;

    /// <summary>Quanto a voz da Azure pode levar: a Alexa corta tudo em 8 s.</summary>
    public static readonly TimeSpan EsperaVoz = TimeSpan.FromSeconds(2.5);

    private int _risada;
    private readonly SemaphoreSlim _ask = new(1, 1);
    private IBrain? _brain;
    private Turn? _turn;

    /// <summary>
    /// Depois da primeira fala, quanto esperar pelo resto do turno antes de responder. Curto:
    /// o resto costuma ser só anotação (memória, emoção); confirmação que chegar depois é
    /// perguntada na próxima fala do dono.
    /// </summary>
    public static readonly TimeSpan Folga = TimeSpan.FromSeconds(0.3);

    /// <summary>Tudo (cérebro + voz) tem que caber nisso: a Alexa desiste em 8 s.</summary>
    public static readonly TimeSpan Limite = TimeSpan.FromSeconds(7.2);

    /// <summary>Quanto o cérebro espera um "sim" falado antes de desistir da confirmação.</summary>
    public static readonly TimeSpan EsperaConfirmacao = TimeSpan.FromSeconds(90);

    /// <summary>Canal do turno: o cérebro sabe que é pela Echo (sem tela) e o registro marca "(pela Alexa)".</summary>
    public const string Canal = "alexa";

    /// <param name="endereco">Começo do endereço público (https://dominio) de onde a Echo busca a fala.</param>
    public async Task<JsonObject> HandleAsync(JsonElement root, string? endereco = null)
    {
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        if (!string.IsNullOrWhiteSpace(endereco)) _baseUrl = endereco.TrimEnd('/');
        var limite = DateTime.UtcNow + Limite;
        Task<JsonObject> SpeakAsync(string text, bool keepOpen, string? endereco) => this.SpeakAsync(text, keepOpen, endereco, limite);
        var request = root.GetProperty("request");
        var type = request.GetProperty("type").GetString();
        switch (type)
        {
            case "LaunchRequest":
                logger.LogInformation("Alexa abriu o Pimpolho");
                Warmup();
                if (_turn is { } antes && antes.HasSaid) return await SpeakAsync(await AskAsync("e aí"), true, endereco);
                // Fechou por silêncio (regra da Echo, não despedida): ele volta sabendo que é continuação.
                var voltando = _semDespedida is { } quando && DateTime.UtcNow - quando < Continuacao;
                _semDespedida = null;
                return await SpeakAsync(voltando ? "Voltei! Pode continuar." : "Oi! Pode falar.", true, endereco);

            case "IntentRequest":
                var intent = request.GetProperty("intent");
                var name = intent.GetProperty("name").GetString();
                switch (name)
                {
                    case "AMAZON.StopIntent":
                        _turn?.Answer(false);
                        return await SpeakAsync(Tchau, false, endereco);
                    case "AMAZON.CancelIntent":
                        // "Cancela", "esquece", "deixa pra lá": no meio do papo é desistir do assunto, não ir embora.
                        if (_turn?.AwaitingAnswer == true) return await SpeakAsync(await AskAsync("não"), true, endereco);
                        return await SpeakAsync("Beleza, deixa pra lá. Quer falar de outra coisa?", true, endereco);
                    case "AMAZON.YesIntent" or "AMAZON.NoIntent":
                        // "Sim"/"não" é resposta: da confirmação ou de uma pergunta dele na conversa.
                        return await SpeakAsync(await AskAsync(name == "AMAZON.YesIntent" ? "sim" : "não"), true, endereco);
                    case "AMAZON.HelpIntent":
                        return await SpeakAsync("É só falar comigo normal, do jeito que você fala no app. Pra sair, diz tchau.", true, endereco);
                    case "ConversaIntent":
                        var text = Slot(intent, "texto");
                        if (string.IsNullOrWhiteSpace(text)) return await SpeakAsync("Não entendi. Fala de novo?", true, endereco);
                        if (Saindo(text) && _turn?.AwaitingAnswer != true) return await SpeakAsync(Tchau, false, endereco);
                        // "Até amanhã, vou dormir": ele responde a despedida do jeito dele e aí fecha.
                        var despedida = Despedida(text) && _turn?.AwaitingAnswer != true;
                        var pensando = AskAsync(text);
                        if (await Task.WhenAny(pensando, Task.Delay(EsperaHmm)) != pensando) _ = HmmAsync(root);
                        var resposta = await pensando;
                        var pronto = await SpeakAsync(resposta, !despedida, endereco);
                        logger.LogInformation("Alexa ouviu \"{Texto}\" e respondeu em {Ms} ms: \"{Resposta}\"",
                            text, relogio.ElapsedMilliseconds, resposta);
                        return pronto;
                    default:
                        // FallbackIntent: a Alexa não entregou a frase. Fica aberto (em vez de devolver pra Alexa)
                        // e deixa no log, pra saber se o modelo da skill precisa de mais exemplos.
                        logger.LogInformation("Alexa não entregou a frase pro Pimpolho ({Intent})", name);
                        return await SpeakAsync("Não peguei direito. Fala de novo, de outro jeito?", true, endereco);
                }

            default:
                // SessionEndedRequest e afins: a Alexa só quer um ok. Confirmação sem resposta = não.
                // O motivo vai pro log: se a Echo recusou a resposta, aqui vem o porquê (error.message).
                logger.LogInformation("Alexa fechou o Pimpolho ({Tipo}): motivo {Motivo}, erro {Erro}",
                    type,
                    request.TryGetProperty("reason", out var motivo) ? motivo.ToString() : "-",
                    request.TryGetProperty("error", out var erro) ? erro.ToString() : "-");
                if (type == "SessionEndedRequest"
                    && !(request.TryGetProperty("reason", out var r) && r.GetString() == "USER_INITIATED"))
                    _semDespedida = DateTime.UtcNow;
                _turn?.Answer(false);
                return new JsonObject { ["version"] = "1.0", ["response"] = new JsonObject() };
        }
    }

    /// <summary>
    /// "Alexa, abre o Pimpolho" já acorda o cérebro (o Claude Code fecha quando fica parado),
    /// enquanto a Echo ainda está dizendo oi: a primeira pergunta sai bem mais rápido.
    /// </summary>
    private void Warmup()
    {
        _ = Task.Run(() =>
        {
            try { _brain = brains.Create(); }
            catch (Exception ex) { logger.LogWarning(ex, "Não consegui acordar o cérebro pra Alexa"); }
        });
        _ = Task.Run(PrepararHmmsAsync);
    }

    private const string Tchau = "Tchau! Tô por aqui.";

    /// <summary>Até quanto tempo depois de fechar por silêncio o "abre o Pimpolho" conta como continuação.</summary>
    public static readonly TimeSpan Continuacao = TimeSpan.FromMinutes(30);
    private DateTime? _semDespedida;

    /// <summary>
    /// Despedida de verdade dita no meio do papo ("tchau", "até amanhã", "vou dormir"): a conversa só
    /// acaba assim (ou com "sair"/"chega"). "Valeu" e "boa noite" sozinhos não contam: são obrigado e oi.
    /// </summary>
    public static bool Despedida(string text) => Regex.IsMatch(text.Trim().ToLowerInvariant(),
        @"\btchau(?:zinho)?\b|^(?:então\s+|bom\s+|beleza\s+|valeu\s+)?(?:até\s+(?:amanhã|mais|logo|depois|a próxima)|vou\s+(?:dormir|nessa|indo|sair|deitar)|fui|falou\s+pimpolho|valeu\s+pimpolho|boa\s+noite\s+pimpolho)\b");

    private async Task PrepararHmmsAsync()
    {
        if (audio is null || voz is null) return;
        foreach (var hmm in Hmms)
        {
            if (audio.JaTem(hmm) is not null) continue;
            try
            {
                using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                if (await voz(hmm, limite.Token) is { } mp3) audio.Guardar(hmm, mp3);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Hmm da Alexa não ficou pronto"); }
        }
    }

    /// <summary>
    /// Resposta progressiva da Alexa: enquanto o cérebro pensa, a Echo já toca um "hmm, deixa eu
    /// ver" com a voz dele (a espera parece bem menor). Só com o áudio dele pronto: com a voz da
    /// Alexa no meio ficava estranho. Se falhar, ninguém percebe.
    /// </summary>
    private async Task HmmAsync(JsonElement root)
    {
        try
        {
            if (enviar is null || audio is null) return;
            var system = root.GetProperty("context").GetProperty("System");
            var endpoint = system.GetProperty("apiEndpoint").GetString();
            var token = system.GetProperty("apiAccessToken").GetString();
            var requestId = root.GetProperty("request").GetProperty("requestId").GetString();
            var hmm = Hmms[_hmm++ % Hmms.Count];
            if (endpoint is null || token is null || requestId is null || audio.JaTem(hmm) is not { } id || _baseUrl is null)
            {
                _ = Task.Run(PrepararHmmsAsync);
                return;
            }
            var corpo = new JsonObject
            {
                ["header"] = new JsonObject { ["requestId"] = requestId },
                ["directive"] = new JsonObject
                {
                    ["type"] = "VoicePlayer.Speak",
                    ["speech"] = $"<speak><audio src=\"{_baseUrl}/alexa/audio/{id}.mp3\"/></speak>",
                },
            };
            using var pedido = new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/v1/directives")
            {
                Content = new StringContent(corpo.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var resposta = await enviar(pedido);
            if (!resposta.IsSuccessStatusCode)
                logger.LogInformation("Hmm da Alexa recusado: {Status}", (int)resposta.StatusCode);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogDebug(ex, "Hmm da Alexa falhou");
        }
    }

    private string? _baseUrl;

    /// <summary>
    /// "Sair", "tchau", "chega": a frase livre pode engolir o pedido de sair antes da Alexa
    /// reconhecer o "pare" dela, então a gente mesmo fecha.
    /// </summary>
    public static bool Saindo(string text) => Regex.IsMatch(text.Trim().ToLowerInvariant(),
        @"^(?:(?:tchau|sair|sai|pode sair|chega|fecha|fechar|desliga|parar|pare|para|encerrar|encerra|tchauzinho)(?:\s+(?:pimpolho|o pimpolho|por hoje|obrigado|obrigada))?|sai do pimpolho|fecha o pimpolho)[.!]*$");

    /// <summary>"Sim", "pode", "manda ver"... Qualquer outra coisa (ou um "não" no meio) é não.</summary>
    public static bool Sim(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (Regex.IsMatch(t, @"\b(?:não|nao|nem|espera|cancela)\b")) return false;
        return Regex.IsMatch(t, @"^(?:sim|pode|confirm\w*|manda|bora|isso|claro|ok|okay|beleza|fechou|faz|faça|positivo|aham|uhum|com certeza|certo|vai)\b");
    }

    /// <summary>"E aí?", "continua": quer o resto do que eu tava falando.</summary>
    private static bool Continuando(string text) => Regex.IsMatch(text.Trim().ToLowerInvariant(),
        @"^(?:e aí|e ai|e então|e entao|e daí|e dai|continua|continue|e|fala|e agora|termina|o resto)[?.!]*$");

    /// <summary>
    /// Uma fala do dono pela Echo. Responde assim que o cérebro falar (sem esperar ele terminar
    /// de anotar memória e afins), ou quando ele pedir uma confirmação. Se nada sair até o limite
    /// da Alexa, a resposta fica pro próximo "e aí?".
    /// </summary>
    public async Task<string> AskAsync(string text)
    {
        await _ask.WaitAsync();
        try
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(options.EsperaSegundos);
            var turn = _turn;
            if (turn is not null && turn.AwaitingAnswer)
            {
                turn.Answer(Sim(text));
                return await CollectAsync(turn, deadline);
            }
            // A confirmação chegou depois da resposta (o cérebro pediu enquanto a Echo falava): pergunta agora.
            if (turn is not null && turn.ShouldAsk) return turn.Take();
            if (turn is not null && !turn.Delivered && (!turn.Done.IsCompleted || turn.HasSaid))
            {
                // A anterior ainda não chegou no dono (pensando, ou pronta esperando o "e aí?"): ela vem
                // primeiro. Pergunta nova no meio não se perde calada: ele pede pra repetir.
                var anterior = await CollectAsync(turn, deadline);
                return Continuando(text) || !turn.Delivered ? anterior : anterior + " Essa era a anterior; repete a nova?";
            }
            if (turn is not null && turn.HasSaid && Continuando(text))
                return await CollectAsync(turn, deadline);
            if (turn is not null && !turn.Done.IsCompleted)
            {
                // A anterior já respondeu e está terminando (memória, pedido): espera um pouco, que
                // ela pode pedir confirmação; e a nova ia ficar na fila atrás dela de qualquer jeito.
                await SettleAsync(turn, Min(deadline, DateTime.UtcNow + TimeSpan.FromSeconds(2)));
                if (turn.ShouldAsk) return turn.Take();
            }

            turn = new Turn();
            turn.Done = RunTurnAsync(text, turn);
            _turn = turn;
            return await CollectAsync(turn, deadline);
        }
        finally
        {
            _ask.Release();
        }
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    /// <summary>Espera o turno terminar ou pedir confirmação, até o limite.</summary>
    private static async Task SettleAsync(Turn turn, DateTime until)
    {
        while (!turn.Done.IsCompleted && !turn.ShouldAsk)
        {
            var changed = turn.Changed;
            var wait = until - DateTime.UtcNow;
            if (wait <= TimeSpan.Zero || turn.Done.IsCompleted || turn.ShouldAsk) return;
            await Task.WhenAny(changed, turn.Done, Task.Delay(wait));
        }
    }

    private async Task<string> CollectAsync(Turn turn, DateTime deadline)
    {
        while (true)
        {
            var now = DateTime.UtcNow;
            var changed = turn.Changed;
            if (turn.ShouldAsk || turn.Done.IsCompleted
                || (turn.FirstUndelivered is { } first && now - first >= Folga)
                || now >= deadline)
            {
                var said = turn.Take();
                if (turn.Done.IsCompleted && !turn.HasSaid && ReferenceEquals(_turn, turn)) _turn = null;
                if (said.Length > 0) return said;
                if (turn.Done.IsCompleted) return turn.Delivered ? "Pronto." : "Hmm, fiquei sem palavras.";
                return turn.Waited++ == 0
                    ? "Hmm, deixa eu pensar nessa... me pergunta 'e aí?' daqui a pouquinho."
                    : "Ainda tô pensando... pergunta de novo daqui a pouquinho.";
            }
            var until = deadline;
            if (turn.FirstUndelivered is { } f && f + Folga < until) until = f + Folga;
            var wait = until - now;
            if (wait > TimeSpan.Zero) await Task.WhenAny(changed, turn.Done, Task.Delay(wait));
        }
    }

    private async Task RunTurnAsync(string text, Turn turn)
    {
        var sink = new SpeechSink(turn);
        try
        {
            var brain = _brain ??= brains.Create();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            await brain.HandleAsync(new BrainTurn(text, null, Canal), sink, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Pimpolho pela Alexa falhou");
            turn.Say("Minha cabeça deu um nó agora. Tenta de novo daqui a pouco?");
        }
    }

    /// <summary>Um turno do cérebro: o que ele já falou e ainda não chegou na Echo, e a confirmação pendente.</summary>
    private sealed class Turn
    {
        private readonly object _gate = new();
        private readonly List<string> _said = [];
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource<bool>? _confirmation;
        private bool _asked;

        public Task Done { get; set; } = Task.CompletedTask;
        public bool Delivered { get; private set; }
        public int Waited { get; set; }
        public DateTime? FirstUndelivered { get; private set; }
        public Task Changed { get { lock (_gate) return _changed.Task; } }
        public bool HasSaid { get { lock (_gate) return _said.Count > 0; } }
        public bool ShouldAsk { get { lock (_gate) return _confirmation is not null && !_asked; } }
        public bool AwaitingAnswer { get { lock (_gate) return _confirmation is { Task.IsCompleted: false } && _asked; } }

        public void Say(string text)
        {
            lock (_gate)
            {
                _said.Add(text);
                FirstUndelivered ??= DateTime.UtcNow;
                Pulse();
            }
        }

        public Task<bool> Ask(string question)
        {
            lock (_gate)
            {
                _said.Add(question);
                _confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _asked = false;
                Pulse();
                return _confirmation.Task;
            }
        }

        public void Answer(bool yes) => _confirmation?.TrySetResult(yes);

        public string Take()
        {
            lock (_gate)
            {
                var text = string.Join(" ", _said);
                if (_said.Count > 0) Delivered = true;
                _said.Clear();
                FirstUndelivered = null;
                if (_confirmation is not null) _asked = true;
                return text;
            }
        }

        private void Pulse()
        {
            var old = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            old.TrySetResult();
        }
    }

    private static string? Slot(JsonElement intent, string slot) =>
        intent.TryGetProperty("slots", out var slots) && slots.TryGetProperty(slot, out var s)
            && s.TryGetProperty("value", out var v) ? v.GetString() : null;

    /// <summary>
    /// A resposta com a voz do Pimpolho: a fala da Thalita em MP3 (e a risadinha, se ele riu)
    /// num &lt;audio&gt; que a Echo busca aqui. Sem a Azure, ou se ela demorar, vai a voz da Alexa.
    /// </summary>
    public async Task<JsonObject> SpeakAsync(string text, bool keepOpen, string? endereco, DateTime? limite = null)
    {
        // A voz ganha o que sobrou do tempo da Alexa (até 2,5 s); se não sobrou, vai a voz dela mesma.
        var espera = EsperaVoz;
        if (limite is { } l && l - DateTime.UtcNow < espera) espera = l - DateTime.UtcNow;
        if (espera < TimeSpan.FromSeconds(0.4)) return Speak(text, keepOpen);
        // As duas falas ao mesmo tempo: em fila, a resposta mais o "Mais alguma coisa?" podiam passar dos 8 s.
        var falando = AudioSsmlAsync(text, endereco, risada: true, espera);
        var perguntando = keepOpen ? AudioSsmlAsync("Mais alguma coisa?", endereco, risada: false, espera) : Task.FromResult<string?>(null);
        var fala = await falando;
        var reprompt = await perguntando;
        return fala is null ? Speak(text, keepOpen) : Response(fala, keepOpen, reprompt);
    }

    /// <summary>A resposta só em texto, falada pela voz da própria Alexa (ou a do Polly escolhida).</summary>
    public JsonObject Speak(string text, bool keepOpen)
    {
        var body = SecurityElement.Escape(Laugh.Has(text) ? Laugh.Strip(text) : text);
        if (!string.IsNullOrWhiteSpace(options.Voz))
            body = $"<voice name=\"{SecurityElement.Escape(options.Voz.Trim())}\">{body}</voice>";
        return Response($"<speak>{body}</speak>", keepOpen, null);
    }

    private static JsonObject Response(string ssml, bool keepOpen, string? repromptSsml)
    {
        var response = new JsonObject
        {
            ["outputSpeech"] = new JsonObject { ["type"] = "SSML", ["ssml"] = ssml },
            ["shouldEndSession"] = !keepOpen,
        };
        if (keepOpen)
            response["reprompt"] = new JsonObject
            {
                ["outputSpeech"] = repromptSsml is null
                    ? new JsonObject { ["type"] = "PlainText", ["text"] = "Mais alguma coisa?" }
                    : new JsonObject { ["type"] = "SSML", ["ssml"] = repromptSsml },
            };
        return new JsonObject { ["version"] = "1.0", ["response"] = response };
    }

    private async Task<string?> AudioSsmlAsync(string text, string? endereco, bool risada, TimeSpan espera)
    {
        if (audio is null || voz is null || string.IsNullOrWhiteSpace(endereco)) return null;
        var riu = risada && Laugh.Has(text);
        var limpo = riu ? Laugh.Strip(text) : text;
        var partes = new List<string>();
        if (riu) partes.Add(AlexaAudio.Risadas[_risada++ % AlexaAudio.Risadas.Count]);
        if (!string.IsNullOrWhiteSpace(limpo))
        {
            var id = audio.JaTem(limpo);
            if (id is null)
            {
                byte[]? mp3 = null;
                try
                {
                    using var limite = new CancellationTokenSource(espera);
                    mp3 = await voz(limpo, limite.Token);
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Voz do Pimpolho na Alexa falhou ({Error}); vai a voz da Alexa", ex.Message);
                }
                if (mp3 is null) return null;
                id = audio.Guardar(limpo, mp3);
            }
            partes.Add(id);
        }
        if (partes.Count == 0) return null;
        var baseUrl = endereco.TrimEnd('/');
        return "<speak>" + string.Concat(partes.Select(p => $"<audio src=\"{baseUrl}/alexa/audio/{p}.mp3\"/>")) + "</speak>";
    }

    /// <summary>Junta o que o cérebro "falaria" no app; o resto (animação, tela) não tem na Echo.</summary>
    private sealed class SpeechSink(Turn turn) : IActionSink
    {
        private bool _alarmeAvisado;

        public Task SendActionAsync(string name, JsonObject args, CancellationToken ct)
        {
            if (name == "falar" && args["texto"]?.ToString() is { Length: > 0 } fala) turn.Say(fala);
            else if (name == "mostrar_painel" && args["texto"]?.ToString() is { Length: > 0 } painel) turn.Say(Plain(painel));
            // Alarme/timer/lembrete moram no app (tocam no celular): pela Echo não iam tocar e ele
            // diria "pronto" à toa. Avisa de verdade.
            else if (name == "alarme" && !_alarmeAvisado)
            {
                _alarmeAvisado = true;
                turn.Say("Ah, mas alarme e lembrete eu só consigo pôr pelo app, tocando no celular. Pela Echo, pede direto pra Alexa.");
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// Confirmação falada: ele pergunta e o "sim" do dono pela Echo libera. E-mail fica só
        /// no app, vendo destinatário e texto na tela (falado, qualquer um perto da Echo confirmaria).
        /// </summary>
        public async Task<bool> RequestConfirmationAsync(string title, string summary, CancellationToken ct)
        {
            if (title.Contains("e-mail", StringComparison.OrdinalIgnoreCase))
            {
                turn.Say("E-mail eu só mando pelo app, pra você conferir na tela antes.");
                return false;
            }
            var question = $"{title.TrimEnd('?')}: {Resumo(summary)}? Fala sim ou não.";
            var answer = turn.Ask(question);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(EsperaConfirmacao);
            try { return await answer.WaitAsync(limit.Token); }
            catch (OperationCanceledException) { return false; }
        }

        /// <summary>O que confirmar, curtinho pra voz: o título do pedido (ou a primeira linha).</summary>
        private static string Resumo(string summary)
        {
            var lines = summary.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var line = lines.FirstOrDefault(l => l.StartsWith("titulo:")) ?? lines.FirstOrDefault() ?? "";
            var value = line.Contains(':') ? line[(line.IndexOf(':') + 1)..] : line;
            var clean = Plain(value.Trim().Trim('"'));
            return clean.Length <= 150 ? clean : clean[..150].TrimEnd() + "...";
        }

        /// <summary>Painel vira fala: sem markdown nem links, e curtinho.</summary>
        private static string Plain(string text)
        {
            var clean = Regex.Replace(text, @"https?://\S+", "");
            clean = Regex.Replace(clean, @"[*_#`>\[\]()|-]+", " ");
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            return clean.Length <= 400 ? clean : clean[..400].TrimEnd() + "...";
        }
    }
}
