# Core do Pimpolho num container (pra rodar na nuvem — ver render.yaml na raiz).
#   docker build -t pimpolho-core pimpolho-core
#   docker run -p 8080:8080 -e ANTHROPIC_API_KEY=... -e PIMPOLHO__TOKEN=... pimpolho-core
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Pimpolho.Core/Pimpolho.Core.csproj src/Pimpolho.Core/
RUN dotnet restore src/Pimpolho.Core/Pimpolho.Core.csproj
COPY src/ src/
RUN dotnet publish src/Pimpolho.Core/Pimpolho.Core.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
# Conversas, gasto do dia e o modelo de voz (baixado no 1º uso) ficam aqui.
ENV Pimpolho__DataDir=/data
RUN mkdir -p /data
# A nuvem diz a porta em $PORT (Render, Railway, Fly...); sem ela, 8080.
CMD ["sh", "-c", "exec dotnet Pimpolho.Core.dll --urls http://0.0.0.0:${PORT:-8080}"]
