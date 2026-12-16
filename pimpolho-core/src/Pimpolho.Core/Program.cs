using Anthropic;
using Pimpolho.Core;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Alexa;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Diagnostico;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Safety;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Speech;
using Pimpolho.Core.Tasks;

var builder = WebApplication.CreateBuilder(args);
var subscriptionToken = SubscriptionToken.Sanitize();


var options = builder.Configuration.GetSection("Pimpolho").Get<PimpolhoOptions>() ?? new PimpolhoOptions();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(new ProjectQueue(Path.Combine(options.DataDir, "projetos")));
builder.Services.AddSingleton(new SpendGuard(Path.Combine(options.DataDir, "gasto.json"), options.DailyBudgetUsd));
var agentOptions = builder.Configuration.GetSection("Agent").Get<AgentOptions>() ?? new AgentOptions();
if (string.IsNullOrWhiteSpace(agentOptions.WorkspaceDir))
    agentOptions.WorkspaceDir = Path.Combine(options.DataDir, "agente");
// Na nuvem: com um token do GitHub (GH_TOKEN), o agente de projetos liga sozinho
// e projeto novo vira repositório privado (no PC, a pasta local continua).
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GH_TOKEN")))
{
    agentOptions.Enabled = true;
    agentOptions.PublishNewProjects = true;
}
builder.Services.AddSingleton(agentOptions);
builder.Services.AddSingleton<ICommandRunner, ProcessRunner>();
builder.Services.AddSingleton<ProjectAgent>();
builder.Services.AddSingleton<SessionHub>();
var timings = new Timings();
builder.Services.AddSingleton(timings);
// Avisos (resultado de rotinas e projetos): vão pro app se ele estiver aberto, senão esperam ele conectar.
builder.Services.AddSingleton(sp => new NoticeBoard(Path.Combine(options.DataDir, "avisos"),
    sp.GetRequiredService<SessionHub>(), sp.GetRequiredService<ILogger<NoticeBoard>>()));
// E-mail pelo conector do Gmail do claude.ai (Pimpolho__Email=true + Claude Code logado com /login).
Pimpolho.Core.Email.IEmailSender? emailSender = null;
if (options.Email)
    emailSender = new Pimpolho.Core.Email.ClaudeEmailSender(options, new ProcessRunner());
// Rotinas (ex: vagas toda manhã) rodam com o Claude Code da assinatura.
var routineStore = SubscriptionToken.Available(options) ? new RoutineStore(Path.Combine(options.DataDir, "rotinas.json")) : null;
if (routineStore is not null)
{
    builder.Services.AddSingleton(routineStore);
    builder.Services.AddHostedService<RoutineRunner>();
}

var speechOptions = builder.Configuration.GetSection("Speech").Get<SpeechOptions>() ?? new SpeechOptions();
builder.Services.AddSingleton(speechOptions);
builder.Services.AddSingleton(sp => new WhisperSpeechToText(
    speechOptions,
    string.IsNullOrWhiteSpace(speechOptions.ModelDir) ? Path.Combine(options.DataDir, "modelos") : speechOptions.ModelDir,
    sp.GetRequiredService<ILogger<WhisperSpeechToText>>()));
builder.Services.AddSingleton<IStreamingSpeechToText>(sp => new AzureStreamingSpeechToText(
    speechOptions, sp.GetRequiredService<ILogger<AzureStreamingSpeechToText>>()));
// Ouvido: a Azure (se tiver a chave), com o Whisper da VM de reserva.
builder.Services.AddSingleton<ISpeechToText>(sp => new FallbackSpeechToText(
    new AzureSpeechToText(speechOptions, new HttpClient(), sp.GetRequiredService<ILogger<AzureSpeechToText>>()),
    sp.GetRequiredService<WhisperSpeechToText>(),
    sp.GetRequiredService<ILogger<FallbackSpeechToText>>()));
builder.Services.AddHostedService<SpeechWarmup>();
// Voz: a da Azure (Thalita) ou a do Google se tiver a chave; a local (Piper/Kokoro) fica de reserva.
if (string.IsNullOrWhiteSpace(speechOptions.GoogleKey))
    speechOptions.GoogleKey = Environment.GetEnvironmentVariable("GOOGLE_TTS_KEY") ?? "";
if (string.IsNullOrWhiteSpace(speechOptions.AzureKey))
    speechOptions.AzureKey = Environment.GetEnvironmentVariable("AZURE_SPEECH_KEY") ?? "";
if (Environment.GetEnvironmentVariable("AZURE_SPEECH_REGION") is { Length: > 0 } azureRegion)
    speechOptions.AzureRegion = azureRegion;
// A Thalita é uma só: a mesma instância fala no app e na Alexa (em MP3).
builder.Services.AddSingleton(sp =>
    new AzureTextToSpeech(speechOptions, new HttpClient(), sp.GetRequiredService<ILogger<AzureTextToSpeech>>()));
builder.Services.AddSingleton<ITextToSpeech>(sp => new FallbackTextToSpeech(
    sp.GetRequiredService<AzureTextToSpeech>(),
    new FallbackTextToSpeech(
        new GoogleTextToSpeech(speechOptions, new HttpClient(), sp.GetRequiredService<ILogger<GoogleTextToSpeech>>()),
        new PiperTextToSpeech(speechOptions, new ProcessRunner(), sp.GetRequiredService<ILogger<PiperTextToSpeech>>())),
    "azure"));
builder.Services.AddHostedService<AgentWorker>();
var repoNames = agentOptions.Repos.Keys.Concat(agentOptions.GitHubRepos.Keys).Distinct().ToList();
// Auto-desenvolvimento: com o agente ligado (GH_TOKEN), ele pode aplicar o pull request que fez em si mesmo.
if (agentOptions.Enabled) builder.Services.AddSingleton<PullRequestMerger>();
builder.Services.AddSingleton(sp => ToolCatalog.CreateDefault(sp.GetRequiredService<ProjectQueue>(), repoNames, routineStore,
    emailSender, sp.GetService<PullRequestMerger>()));
builder.Services.AddSingleton(new MemoryStore(Path.Combine(options.DataDir, "memoria.json")));
builder.Services.AddSingleton<IClaudeProcessFactory, ClaudeProcessFactory>();
builder.Services.AddSingleton(sp => new SubscriptionMind(
    sp.GetRequiredService<IClaudeProcessFactory>(), sp.GetRequiredService<ToolExecutor>(), options,
    sp.GetRequiredService<MemoryStore>(), repoNames, sp.GetRequiredService<ILoggerFactory>().CreateLogger<SubscriptionMind>(),
    routineStore, options.Email, timings));
builder.Services.AddSingleton<ToolExecutor>();
builder.Services.AddSingleton<OfflineBrainFactory>();
builder.Services.AddSingleton<IBrainFactory>(sp => BrainSelection.Choose(sp, options));
var alexaOptions = builder.Configuration.GetSection("Alexa").Get<AlexaOptions>() ?? new AlexaOptions();
if (string.IsNullOrWhiteSpace(alexaOptions.SkillId))
    alexaOptions.SkillId = Environment.GetEnvironmentVariable("ALEXA_SKILL_ID") ?? "";
builder.Services.AddSingleton(alexaOptions);
builder.Services.AddSingleton(sp => new AlexaVerifier(alexaOptions, AlexaVerifier.HttpFetcher(new HttpClient())));
builder.Services.AddSingleton<AlexaAudio>();
builder.Services.AddSingleton(sp =>
{
    var azure = sp.GetRequiredService<AzureTextToSpeech>();
    // Sem a Azure configurada (ou desligado por opção) a Echo fala com a voz dela mesma.
    Func<string, CancellationToken, Task<byte[]?>>? voz = alexaOptions.VozDoPimpolho && azure.Ready
        ? (texto, ct) => azure.SynthesizeAsync(texto, AzureTextToSpeech.Mp3Format, ct)
        : null;
    return new AlexaBridge(sp.GetRequiredService<IBrainFactory>(), alexaOptions,
        sp.GetRequiredService<ILogger<AlexaBridge>>(), sp.GetRequiredService<AlexaAudio>(), voz,
        new HttpClient { Timeout = TimeSpan.FromSeconds(5) }.SendAsync);
});

// Log recente na memória, pro /admin/logs (diagnóstico sem precisar abrir o terminal da VM).
var logRecente = new LogRecente();
builder.Logging.AddProvider(new LogRecenteProvider(logRecente));
builder.Services.AddSingleton(logRecente);
var app = builder.Build();

// Teste da voz (CI e PC de casa): fala 3 frases e mostra quanto demorou cada uma.
if (args.Contains("--testar-voz"))
{
    var voz = app.Services.GetRequiredService<ITextToSpeech>();
    if (!voz.Ready) { Console.WriteLine("voz desligada (sem Piper ou sem modelo)"); return 1; }
    foreach (var frase in new[] { "Oi! Eu sou o Pimpolho.", "Hmm... deixa eu ver. Eita, que legal!", "Tudo certo por aqui." })
    {
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var wav = await voz.SynthesizeAsync(frase, CancellationToken.None);
        Console.WriteLine($"{(wav is null ? "FALHOU" : $"{wav.Length} bytes")} em {relogio.ElapsedMilliseconds} ms: {frase}");
        if (wav is null || wav.Length < 1000) return 1;
    }
    (voz as IDisposable)?.Dispose();
    return 0;
}
if (args.Contains("--testar-ouvido"))
{
    // Fala frases com a voz do Pimpolho e passa pelo Whisper: mede o modo rápido contra o normal.
    var voz = app.Services.GetRequiredService<ITextToSpeech>();
    var ouvido = app.Services.GetRequiredService<WhisperSpeechToText>();
    if (!voz.Ready)
    {
        Console.WriteLine("sem voz ou sem Whisper");
        return 1;
    }
    speechOptions.Enabled = true;
    await ouvido.InitializeAsync(CancellationToken.None);
    if (!ouvido.Ready) { Console.WriteLine("Whisper: " + ouvido.Status); return 1; }
    foreach (var frase in new[] { "Pimpolho, que horas são?", "Ei, Pimpolho!", "Me lembra de tirar o lixo amanhã às oito da manhã, por favor." })
    {
        var wav = await voz.SynthesizeAsync(frase, CancellationToken.None);
        if (wav is null) { Console.WriteLine("voz falhou"); return 1; }
        var (pcm, taxa, canais) = Wav.ToPcm16(wav);
        var amostras = AudioConvert.Pcm16ToWhisper(pcm, taxa, canais);
        foreach (var rapido in new[] { true, false, true })
        {
            speechOptions.Fast = rapido;
            var relogio = System.Diagnostics.Stopwatch.StartNew();
            var texto = await ouvido.TranscribeAsync(amostras, CancellationToken.None);
            Console.WriteLine($"{(rapido ? "rápido" : "normal")} {relogio.ElapsedMilliseconds} ms ({amostras.Length / 16000.0:0.0} s): \"{texto}\" <- {frase}");
        }
    }
    ouvido.Dispose();
    return 0;
}
// Aquece a voz assim que o servidor sobe: o Piper carrega o modelo agora, e não na
// primeira fala (que senão demora vários segundos a mais, principalmente acordando no Render).
app.Lifetime.ApplicationStarted.Register(() =>
{
    var voz = app.Services.GetRequiredService<ITextToSpeech>();
    if (voz.Ready) _ = Task.Run(() => voz.SynthesizeAsync("Oi.", CancellationToken.None));
});
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

// Pimpolho pela Echo (skill privada do dono). Só responde a pedido assinado pela Amazon
// e da skill configurada (ALEXA_SKILL_ID); sem o id, o endereço nem existe.
app.MapPost("/alexa", async (HttpContext context, AlexaVerifier verifier, AlexaBridge alexa, ILoggerFactory loggers) =>
{
    if (string.IsNullOrWhiteSpace(alexaOptions.SkillId)) return Results.NotFound();
    using var buffer = new MemoryStream();
    await context.Request.Body.CopyToAsync(buffer);
    var body = buffer.ToArray();
    var problem = await verifier.CheckAsync(context.Request.Headers["SignatureCertChainUrl"],
        context.Request.Headers["Signature-256"].FirstOrDefault() ?? context.Request.Headers["Signature"].FirstOrDefault(), body);
    if (problem is not null)
    {
        loggers.CreateLogger("Alexa").LogWarning("Pedido da Alexa recusado: {Problem}", problem);
        return Results.BadRequest();
    }
    using var json = System.Text.Json.JsonDocument.Parse(body);
    // O Caddy repassa o domínio original: é por ele que a Echo vai buscar a fala.
    var endereco = string.IsNullOrWhiteSpace(alexaOptions.EnderecoPublico)
        ? $"https://{context.Request.Host}"
        : alexaOptions.EnderecoPublico;
    return Results.Json(await alexa.HandleAsync(json.RootElement, endereco));
});

// Últimas linhas do log, com a mesma senha do app (Authorization: Bearer ...). Ex.: /admin/logs?filtro=alexa|azure
app.MapGet("/admin/logs", (HttpContext context, LogRecente log, string? filtro, int? linhas) =>
    !LogRecente.Autorizado(options.Token, context.Request.Headers.Authorization.FirstOrDefault())
        ? Results.NotFound()
        : Results.Text(string.Join("\n", log.Ultimas(linhas ?? 200, filtro)) + "\n", "text/plain; charset=utf-8"));

// A fala em MP3 que a Echo busca (nome aleatório, some em minutos).
app.MapGet("/alexa/audio/{id}.mp3", (string id, AlexaAudio audio) =>
    string.IsNullOrWhiteSpace(alexaOptions.SkillId) || audio.Pegar(id) is not { } mp3
        ? Results.NotFound()
        : Results.File(mp3, "audio/mpeg"));

app.MapGet("/health", (IBrainFactory brain, SpendGuard spend, AgentOptions agent, SessionHub hub, ISpeechToText stt,
    ITextToSpeech tts) => Results.Ok(new
{
    ok = true,
    version = CoreInfo.Version,
    brain = brain.Name,
    stt = stt.Status,
    agent = agent.Enabled,
    email = options.Email,
    voz = tts.Ready,
    voz_motor = (tts as FallbackTextToSpeech)?.Name,
    modelo = options.SubscriptionModel,
    tempos_ms = timings.Snapshot(),
    sessions = hub.Count,
    spent_today_usd = spend.SpentToday,
    daily_budget_usd = spend.DailyBudget,
}));

app.Map("/ws", async (HttpContext context, IBrainFactory brains, SessionHub hub, ISpeechToText stt,
    SpeechOptions speech, NoticeBoard notices, ITextToSpeech tts, ILoggerFactory loggers, ProjectQueue projectQueue) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var session = new BrainSession(socket, brains.Create(), options, loggers.CreateLogger<BrainSession>(), stt, speech, tts, timings,
        context.RequestServices.GetRequiredService<MemoryStore>(),
        context.RequestServices.GetRequiredService<IStreamingSpeechToText>(),
        context.RequestServices.GetRequiredService<LogRecente>());
    var id = hub.Add(session);
    try
    {
        // O que chegou enquanto o app estava fechado (vagas da manhã, projeto pronto...).
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2), context.RequestAborted);
            await notices.FlushAsync((name, args) => session.SendSpontaneousActionAsync(name, args, context.RequestAborted),
                context.RequestAborted);
            // Pendências do painel de alertas (o app só sabe delas por aqui). Antes, tira as
            // de pull request que o dono já aplicou ou fechou direto no GitHub.
            if (context.RequestServices.GetService<PullRequestMerger>() is { } merger)
            {
                try { await merger.RefreshClosedAsync(context.RequestAborted); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    app.Logger.LogWarning("Não deu pra conferir os pull requests: {Error}", ex.Message);
                }
            }
            await session.SendSpontaneousActionAsync("projetos",
                NoticeBoard.PendingProjects(await projectQueue.ListAsync(context.RequestAborted)), context.RequestAborted);
        }, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
        await session.RunAsync(context.RequestAborted);
    }
    finally
    {
        hub.Remove(id);
    }
});

app.Logger.LogInformation("Pimpolho Core {Version} — cérebro: {Brain}",
    CoreInfo.Version, app.Services.GetRequiredService<IBrainFactory>().Name);
if (subscriptionToken is not null)
    app.Logger.LogInformation("Token da assinatura: {Token}", subscriptionToken);
app.Logger.LogInformation("E-mail (conector do Gmail): {Email}", options.Email ? "ligado" : "desligado");
if (options.Email && subscriptionToken is not null)
    app.Logger.LogWarning("Pimpolho__Email=true, mas o CLAUDE_CODE_OAUTH_TOKEN está definido: com ele o Claude Code " +
        "não carrega os conectores do claude.ai. Tire o token e faça /login no servidor (ver deploy/oracle/LEIAME.md).");

app.Run();
return 0;

/// <summary>Escolhe o cérebro: API do Claude, assinatura (Claude Code) ou offline.</summary>
public static class BrainSelection
{
    public static IBrainFactory Choose(IServiceProvider sp, PimpolhoOptions options)
    {
        var mode = options.Brain.ToLowerInvariant();
        var offline = sp.GetRequiredService<OfflineBrainFactory>();
        if (mode == "offline")
            return offline;
        if (mode == "assinatura" || (mode == "auto" && !HasApiCredentials() && HasSubscriptionToken()))
            return new SubscriptionBrainFactory(sp.GetRequiredService<SubscriptionMind>());
        if (options.DailyBudgetUsd <= 0)
            return offline;
        if (mode == "auto" && !HasApiCredentials())
            return offline;

        return new ClaudeBrainFactory(
            new AnthropicClient(),
            sp.GetRequiredService<ToolCatalog>(),
            sp.GetRequiredService<ToolExecutor>(),
            sp.GetRequiredService<SpendGuard>(),
            options,
            sp.GetRequiredService<ILoggerFactory>());
    }

    /// <summary>Token de `claude setup-token` ou Claude Code logado com /login (assinatura Pro/Max).</summary>
    private static bool HasSubscriptionToken() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN")) || SubscriptionToken.LoggedIn();

    /// <summary>Chave em variável de ambiente, ou um login feito com `ant auth login`.</summary>
    private static bool HasApiCredentials()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_PROFILE")))
            return true;
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Directory.Exists(Path.Combine(config, "anthropic"));
    }
}

/// <summary>
/// Limpa o CLAUDE_CODE_OAUTH_TOKEN: copiado do terminal, ele costuma vir com
/// quebra de linha ou espaço no meio (o token é longo e o terminal quebra a
/// linha), e aí a Anthropic responde "401 Invalid bearer token".
/// </summary>
public static class SubscriptionToken
{
    /// <summary>Devolve um resumo seguro pro log (começo, fim e tamanho), ou null se não houver token.</summary>
    public static string? Sanitize()
    {
        var raw = Environment.GetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN");
        if (string.IsNullOrEmpty(raw)) return null;
        var clean = Clean(raw);
        if (clean != raw) Environment.SetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN", clean);
        return Describe(clean) + (clean != raw ? " (limpei espaços/quebras de linha)" : "");
    }

    /// <summary>
    /// O token só tem letras, números, '-' e '_' (sk-ant-oat01-...). Fica só com isso, a partir do
    /// "sk-ant-": some espaço, quebra de linha, aspas e borda de caixa (│) que vieram junto na cópia.
    /// </summary>
    /// <summary>Claude Code logado com /login (credenciais em ~/.claude): é o jeito que carrega os conectores.</summary>
    public static bool LoggedIn() =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json"));

    /// <summary>Dá pra usar a assinatura (token, login ou cérebro "assinatura" configurado)?</summary>
    public static bool Available(PimpolhoOptions options) =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN")) || LoggedIn()
        || options.Brain.Equals("assinatura", StringComparison.OrdinalIgnoreCase);

    public static string Clean(string raw)
    {
        var kept = new string(raw.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        var start = kept.IndexOf("sk-ant-", StringComparison.Ordinal);
        return start > 0 ? kept[start..] : kept;
    }

    public static string Describe(string token) =>
        token.Length < 20
            ? $"curto demais ({token.Length} caracteres)"
            : $"{token[..14]}…{token[^4..]} ({token.Length} caracteres" +
              (token.StartsWith("sk-ant-oat", StringComparison.Ordinal) ? ")" : ", esperado começar com sk-ant-oat)");
}

public partial class Program;
