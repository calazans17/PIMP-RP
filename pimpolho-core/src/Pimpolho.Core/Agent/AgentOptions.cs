namespace Pimpolho.Core.Agent;

/// <summary>
/// Agente de código (seção "Agent" do appsettings.json). Roda no PC, junto do
/// Core: pega os pedidos de projeto confirmados e usa o Claude Code pra fazer.
/// </summary>
public sealed class AgentOptions
{
    /// <summary>Desligado por padrão: ligar só no PC onde o Claude Code e o gh estão logados.</summary>
    public bool Enabled { get; set; }

    public int PollSeconds { get; set; } = 5;

    public string ClaudeCommand { get; set; } = "claude";

    public string GitCommand { get; set; } = "git";

    public string GhCommand { get; set; } = "gh";

    /// <summary>Vazio = modelo padrão do Claude Code.</summary>
    public string Model { get; set; } = "";

    public int MaxTurns { get; set; } = 40;

    public int TimeoutMinutes { get; set; } = 30;

    /// <summary>
    /// Ferramentas que o Claude Code pode usar sem perguntar. Sem Bash livre:
    /// só comandos de teste/build/leitura do git. Mudanças de arquivo ficam
    /// presas na cópia isolada e só saem como pull request.
    /// </summary>
    public string AllowedTools { get; set; } =
        "Read,Edit,Write,Glob,Grep," +
        "Bash(git status:*),Bash(git diff:*),Bash(git log:*)," +
        "Bash(npm install:*),Bash(npm test:*),Bash(npm run build:*),Bash(npm run test:*)," +
        "Bash(dotnet build:*),Bash(dotnet test:*)," +
        "Bash(python -m pytest:*),Bash(pytest:*)";

    /// <summary>Onde ficam as cópias de trabalho e os projetos novos.</summary>
    public string WorkspaceDir { get; set; } = "";

    /// <summary>Repositórios que o Pimpolho pode mexer: apelido -> pasta local (clone com origin no GitHub).</summary>
    public Dictionary<string, string> Repos { get; set; } = new();
}
