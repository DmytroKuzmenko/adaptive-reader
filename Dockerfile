# Production image: the Angular app built into wwwroot, served by the API on one port (DECISIONS D11, D14).
# Build:  docker build -t adaptive-reader .
# Run:    see compose.yaml (profile "prod") and README, "Deploy".

FROM node:22-bookworm-slim AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY AdaptiveReader.sln Directory.Build.props Directory.Packages.props ./
COPY src/AdaptiveReader.Api/AdaptiveReader.Api.csproj src/AdaptiveReader.Api/
COPY src/AdaptiveReader.Core/AdaptiveReader.Core.csproj src/AdaptiveReader.Core/
COPY src/AdaptiveReader.Providers/AdaptiveReader.Providers.csproj src/AdaptiveReader.Providers/
RUN dotnet restore src/AdaptiveReader.Api/AdaptiveReader.Api.csproj
COPY src/ src/
COPY samples/ samples/
RUN dotnet publish src/AdaptiveReader.Api/AdaptiveReader.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /src/web/dist/web/browser ./wwwroot
# Data-protection keys (they sign the auth cookie) live on a volume so that sessions survive a redeploy.
RUN mkdir -p /keys && chown "$APP_UID" /keys
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    Auth__KeysDirectory=/keys
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AdaptiveReader.Api.dll"]
