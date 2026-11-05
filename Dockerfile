# syntax=docker/dockerfile:1
# Production image: Angular build -> .NET publish -> ASP.NET Core runtime serving the API and the compiled SPA.
# Build:  docker build -t adaptive-reader-app .
# Run:    see docs/DEPLOYMENT.md (docker compose --profile prod ...)

# --- 1. Angular production build -------------------------------------------------------------------------------
FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build
# Output: /web/dist/web/browser

# --- 2. .NET publish -----------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first (cached until a project file or package version changes).
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/AdaptiveReader.Api/AdaptiveReader.Api.csproj src/AdaptiveReader.Api/
COPY src/AdaptiveReader.Core/AdaptiveReader.Core.csproj src/AdaptiveReader.Core/
COPY src/AdaptiveReader.Providers/AdaptiveReader.Providers.csproj src/AdaptiveReader.Providers/
RUN dotnet restore src/AdaptiveReader.Api/AdaptiveReader.Api.csproj
COPY src/ src/
COPY samples/ samples/
RUN dotnet publish src/AdaptiveReader.Api/AdaptiveReader.Api.csproj -c Release --no-restore -o /out /p:UseAppHost=false

# --- 3. Runtime ----------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out ./
COPY --from=web /web/dist/web/browser ./wwwroot

# Cookie encryption keys live on a volume so sessions survive restarts and updates (compose mounts /data/keys).
# Created here so a new named volume inherits the non-root owner.
RUN mkdir -p /data/keys && chown -R app:app /data
USER app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DataProtection__KeysPath=/data/keys
EXPOSE 8080

# The runtime image has no curl; bash's /dev/tcp is enough to ask the health endpoint.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /api/health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]

# `docker compose --profile prod run --rm app --migrate` runs the migration command instead of the web server.
ENTRYPOINT ["dotnet", "AdaptiveReader.Api.dll"]
