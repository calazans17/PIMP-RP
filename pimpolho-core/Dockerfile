# Core do Pimpolho num container (pra rodar na nuvem — ver render.yaml na raiz).
#   docker build -t pimpolho-core pimpolho-core
#   docker run -p 8080:8080 -e CLAUDE_CODE_OAUTH_TOKEN=... -e PIMPOLHO__TOKEN=... pimpolho-core
#   (ou -e ANTHROPIC_API_KEY=... pra usar a API paga)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Pimpolho.Core/Pimpolho.Core.csproj src/Pimpolho.Core/
RUN dotnet restore src/Pimpolho.Core/Pimpolho.Core.csproj
COPY src/ src/
RUN dotnet publish src/Pimpolho.Core/Pimpolho.Core.csproj -c Release -o /app --no-restore

# Claude Code oficial (pacote npm), pro modo assinatura: cérebro pela sua
# assinatura Pro/Max, com CLAUDE_CODE_OAUTH_TOKEN de `claude setup-token`.
FROM node:22-bookworm-slim AS claude
RUN npm install -g @anthropic-ai/claude-code && claude --version

FROM mcr.microsoft.com/dotnet/aspnet:8.0
COPY --from=claude /usr/local /usr/local
# libgomp1: o Whisper (voz) precisa dela; sem isso dá "Failed to load native whisper library".
# git + gh: o agente de projetos clona, faz push e abre pull request (com GH_TOKEN).
RUN apt-get update && apt-get install -y --no-install-recommends libgomp1 git gh ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && claude --version && gh --version
ENV DISABLE_AUTOUPDATER=1 \
    GIT_AUTHOR_NAME=Pimpolho GIT_AUTHOR_EMAIL=pimpolho@users.noreply.github.com \
    GIT_COMMITTER_NAME=Pimpolho GIT_COMMITTER_EMAIL=pimpolho@users.noreply.github.com
WORKDIR /app
COPY --from=build /app .
# Conversas, gasto do dia e o modelo de voz (baixado no 1º uso) ficam aqui.
ENV Pimpolho__DataDir=/data
RUN mkdir -p /data
# A nuvem diz a porta em $PORT (Render, Railway, Fly...); sem ela, 8080.
CMD ["sh", "-c", "exec dotnet Pimpolho.Core.dll --urls http://0.0.0.0:${PORT:-8080}"]
