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

    /// <summary>Onde o CI publica a versão do app (pra avisar quando uma mudança aplicada ficou pronta).</summary>
    public string UpdateInfoUrl { get; set; } =
        "https://raw.githubusercontent.com/calazans17/PIMP-RP/atualizacoes/versao.json";

    /// <summary>
    /// Na nuvem: apelido -> "dono/repositório" no GitHub. O agente clona sozinho (com o GH_TOKEN)
    /// na primeira vez que precisar. Ex: Agent__GitHubRepos__pimpolho=calazans17/PIMP-RP.
    /// </summary>
    public Dictionary<string, string> GitHubRepos { get; set; } = new();

    /// <summary>Projeto novo vira repositório PRIVADO no GitHub (precisa de GH_TOKEN). Senão fica só na pasta.</summary>
    public bool PublishNewProjects { get; set; }
}
