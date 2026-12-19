# syntax=docker/dockerfile:1

# ---------------------------------------------------------------------------
# Build stage
# ---------------------------------------------------------------------------
# The build runs on the builder's own platform: the published app is portable (no native host), so the arm64 image needs no emulation here.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG Channel=local
ARG BuildNumber=0
ARG BuildDate=
WORKDIR /src

# Restore first (better layer caching).
COPY ["global.json", "Directory.Build.props", "nuget.config", "./"]
COPY ["src/TapSale.Domain/TapSale.Domain.csproj", "src/TapSale.Domain/"]
COPY ["src/TapSale.Web/TapSale.Web.csproj", "src/TapSale.Web/"]
COPY ["src/TapSale/TapSale.csproj", "src/TapSale/"]
# MatUi comes from GitHub Packages, which wants a token even to read (build secret nuget_auth_token: CI's GITHUB_TOKEN; never in a layer).
RUN --mount=type=secret,id=nuget_auth_token,required=false \
    NUGET_AUTH_TOKEN="$(cat /run/secrets/nuget_auth_token 2>/dev/null || true)" \
    dotnet restore "src/TapSale/TapSale.csproj"

COPY src src
# Fall back to today's date when BuildDate is not supplied, so the version never ends in "-".
RUN BUILD_DATE="${BuildDate:-$(date -u +%Y%m%d)}" && \
    dotnet publish "src/TapSale/TapSale.csproj" \
    -c Release -o /app/publish --no-restore \
    -p:UseAppHost=false \
    -p:Channel=$Channel -p:BuildNumber=$BuildNumber -p:BuildDate=$BUILD_DATE

# ---------------------------------------------------------------------------
# Runtime stage (ASP.NET Core base image)
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

LABEL org.opencontainers.image.title="TapSale" \
      org.opencontainers.image.description="Die Kasse für Vereine und Feste – antippen, bar kassieren, Rückgeld; auch ohne Netz, mit geteilten Verkaufslisten, Schichten und Auswertungen" \
      org.opencontainers.image.source="https://github.com/Real-TTX/TapSale"

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:9262 \
    HTTP_PORTS="" \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    TZ=Europe/Berlin

EXPOSE 9262

COPY --from=build /app/publish .

# One volume for what the app keeps in files: the keys that protect the sessions, the pictures of the products, the connections of the platform. The database is the
# other container.
RUN mkdir -p /data/keys && chown -R $APP_UID:$APP_UID /data
VOLUME /data
USER $APP_UID

# The app checks itself on /api/health (200 for ok and degraded, 503 for down), so the image needs no curl.
HEALTHCHECK --interval=30s --timeout=8s --start-period=30s --retries=3 \
    CMD ["dotnet", "TapSale.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "TapSale.dll"]
