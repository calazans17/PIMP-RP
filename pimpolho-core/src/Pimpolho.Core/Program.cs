using Anthropic;
using Pimpolho.Core;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Protocol;
using Pimpolho.Core.Safety;
using Pimpolho.Core.Sessions;
using Pimpolho.Core.Tasks;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection("Pimpolho").Get<PimpolhoOptions>() ?? new PimpolhoOptions();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(new ProjectQueue(Path.Combine(options.DataDir, "projetos")));
builder.Services.AddSingleton(new SpendGuard(Path.Combine(options.DataDir, "gasto.json"), options.DailyBudgetUsd));
builder.Services.AddSingleton(sp => ToolCatalog.CreateDefault(sp.GetRequiredService<ProjectQueue>()));
builder.Services.AddSingleton<ToolExecutor>();
builder.Services.AddSingleton<OfflineBrainFactory>();
builder.Services.AddSingleton<IBrainFactory>(sp => BrainSelection.Choose(sp, options));

var app = builder.Build();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

app.MapGet("/health", (IBrainFactory brain, SpendGuard spend) => Results.Ok(new
{
    ok = true,
    version = CoreInfo.Version,
    brain = brain.Name,
    spent_today_usd = spend.SpentToday,
    daily_budget_usd = spend.DailyBudget,
}));

app.Map("/ws", async (HttpContext context, IBrainFactory brains, ILoggerFactory loggers) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var session = new BrainSession(socket, brains.Create(), options, loggers.CreateLogger<BrainSession>());
    await session.RunAsync(context.RequestAborted);
});

app.Logger.LogInformation("Pimpolho Core {Version} — cérebro: {Brain}",
    CoreInfo.Version, app.Services.GetRequiredService<IBrainFactory>().Name);

app.Run();

/// <summary>Escolhe o cérebro: Claude se houver credencial (ou se pedido), senão offline.</summary>
public static class BrainSelection
{
    public static IBrainFactory Choose(IServiceProvider sp, PimpolhoOptions options)
    {
        var mode = options.Brain.ToLowerInvariant();
        var offline = sp.GetRequiredService<OfflineBrainFactory>();
        if (mode == "offline" || options.DailyBudgetUsd <= 0)
            return offline;
        if (mode == "auto" && !HasCredentials())
            return offline;

        return new ClaudeBrainFactory(
            new AnthropicClient(),
            sp.GetRequiredService<ToolCatalog>(),
            sp.GetRequiredService<ToolExecutor>(),
            sp.GetRequiredService<SpendGuard>(),
            options,
            sp.GetRequiredService<ILoggerFactory>());
    }

    /// <summary>Chave em variável de ambiente, ou um login feito com `ant auth login`.</summary>
    private static bool HasCredentials()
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

public partial class Program;
