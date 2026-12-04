using Anthropic;
using Pimpolho.Core;
using Pimpolho.Core.Agent;
using Pimpolho.Core.Brain;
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
builder.Services.AddSingleton(agentOptions);
builder.Services.AddSingleton<ICommandRunner, ProcessRunner>();
builder.Services.AddSingleton<ProjectAgent>();
builder.Services.AddSingleton<SessionHub>();

var speechOptions = builder.Configuration.GetSection("Speech").Get<SpeechOptions>() ?? new SpeechOptions();
builder.Services.AddSingleton(speechOptions);
builder.Services.AddSingleton<ISpeechToText>(sp => new WhisperSpeechToText(
    speechOptions,
    string.IsNullOrWhiteSpace(speechOptions.ModelDir) ? Path.Combine(options.DataDir, "modelos") : speechOptions.ModelDir,
    sp.GetRequiredService<ILogger<WhisperSpeechToText>>()));
builder.Services.AddHostedService<SpeechWarmup>();
builder.Services.AddHostedService<AgentWorker>();
builder.Services.AddSingleton(sp => ToolCatalog.CreateDefault(
    sp.GetRequiredService<ProjectQueue>(), agentOptions.Repos.Keys.ToList()));
builder.Services.AddSingleton<ToolExecutor>();
builder.Services.AddSingleton<OfflineBrainFactory>();
builder.Services.AddSingleton<IBrainFactory>(sp => BrainSelection.Choose(sp, options));

var app = builder.Build();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

app.MapGet("/health", (IBrainFactory brain, SpendGuard spend, AgentOptions agent, SessionHub hub, ISpeechToText stt) => Results.Ok(new
{
    ok = true,
    version = CoreInfo.Version,
    brain = brain.Name,
    stt = stt.Status,
    agent = agent.Enabled,
    sessions = hub.Count,
    spent_today_usd = spend.SpentToday,
    daily_budget_usd = spend.DailyBudget,
}));

app.Map("/ws", async (HttpContext context, IBrainFactory brains, SessionHub hub, ISpeechToText stt,
    SpeechOptions speech, ILoggerFactory loggers) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var session = new BrainSession(socket, brains.Create(), options, loggers.CreateLogger<BrainSession>(), stt, speech);
    var id = hub.Add(session);
    try
    {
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

app.Run();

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
            return new SubscriptionBrainFactory(
                sp.GetRequiredService<ICommandRunner>(),
                sp.GetRequiredService<ToolExecutor>(),
                options,
                sp.GetRequiredService<ILoggerFactory>());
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

    /// <summary>Token de `claude setup-token` (assinatura Pro/Max).</summary>
    private static bool HasSubscriptionToken() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN"));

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
