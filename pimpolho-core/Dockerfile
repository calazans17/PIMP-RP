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

# Voz do Pimpolho: Piper (texto -> fala na CPU, sem internet) + voz pt-BR "faber".
# Leve: é a voz do servidor grátis. ARM (Oracle) e x86 (Render).
FROM debian:bookworm-slim AS piper
ARG TARGETARCH
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates && rm -rf /var/lib/apt/lists/*
RUN case "$TARGETARCH" in arm64) arch=aarch64 ;; *) arch=x86_64 ;; esac \
    && curl -fsSL "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_linux_${arch}.tar.gz" | tar xz -C /opt \
    && voice="https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/pt/pt_BR/faber/medium/pt_BR-faber-medium" \
    && curl -fsSL -o /opt/piper/voz.onnx "$voice.onnx" \
    && curl -fsSL -o /opt/piper/voz.onnx.json "$voice.onnx.json"

FROM mcr.microsoft.com/dotnet/aspnet:8.0
COPY --from=claude /usr/local /usr/local
COPY --from=piper /opt/piper /opt/piper
# libgomp1: o Whisper (voz) precisa dela; sem isso dá "Failed to load native whisper library".
# git + gh: o agente de projetos clona, faz push e abre pull request (com GH_TOKEN).
# libasound2 + libuuid1 + libssl3: a escuta em tempo real da Azure (Speech SDK) carrega essas.
RUN apt-get update && apt-get install -y --no-install-recommends libgomp1 git gh ca-certificates \
        libasound2 libuuid1 libssl3 \
    && rm -rf /var/lib/apt/lists/* \
    && claude --version && gh --version \
    && echo "Oi, eu sou o Pimpolho." | /opt/piper/piper --model /opt/piper/voz.onnx --output_file /tmp/voz.wav \
    && test -s /tmp/voz.wav && rm /tmp/voz.wav
# Voz fofinha (Kokoro, mais natural que o Piper) só quando pedida: KOKORO=1 no build
# (o PC de casa liga, ver deploy/casa/docker-compose.yml). Pede ~400 MB de memória a mais,
# por isso o servidor grátis fica só com o Piper.
ARG KOKORO=0
COPY voz/kokoro_servidor.py /opt/kokoro/kokoro_servidor.py
RUN if [ "$KOKORO" = "1" ]; then \
      apt-get update && apt-get install -y --no-install-recommends python3 python3-venv libsndfile1 curl \
      && rm -rf /var/lib/apt/lists/* \
      && python3 -m venv /opt/kokoro/venv \
      && /opt/kokoro/venv/bin/pip install --no-cache-dir kokoro-onnx==0.6.1 soundfile \
      && base=https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0 \
      && curl -fsSL -o /opt/kokoro/kokoro.onnx "$base/kokoro-v1.0.int8.onnx" \
      && curl -fsSL -o /opt/kokoro/voices.bin "$base/voices-v1.0.bin" \
      && echo "Oi, eu sou o Pimpolho." | /opt/kokoro/venv/bin/python /opt/kokoro/kokoro_servidor.py \
           --model /opt/kokoro/kokoro.onnx --voices /opt/kokoro/voices.bin --output_file /tmp/k.wav \
      && test -s /tmp/k.wav && rm /tmp/k.wav; \
    fi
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
