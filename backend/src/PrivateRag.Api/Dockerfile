# Vault API image (Vault spec §11 "container image build on tags"; ADR-0018).
# Build from the repository root:  docker build -f backend/src/PrivateRag.Api/Dockerfile -t private-rag-api .
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY backend ./backend
RUN dotnet restore backend/src/PrivateRag.Api/PrivateRag.Api.csproj \
 && dotnet publish backend/src/PrivateRag.Api/PrivateRag.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
# Local OCR (ADR-0013): same default language as docs/setup.md (English).
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Stored (encrypted) originals live here; mount a volume and back it up (docs/backup-restore.md).
RUN mkdir -p /app/storage && chown "$APP_UID" /app/storage
VOLUME ["/app/storage"]
# appsettings.json binds to http://localhost:5000 (spec §8.1: localhost by default). Inside a
# container the network is the boundary instead, so listen on all interfaces and publish only
# to the host's loopback:  docker run -p 127.0.0.1:5000:8080 ...
ENV Urls=http://+:8080 \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PrivateRag.Api.dll"]
