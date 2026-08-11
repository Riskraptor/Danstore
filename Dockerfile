# syntax=docker/dockerfile:1.7

# ============================================
# Build stage
# ============================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore deps with a small initial copy for layer caching.
COPY ["StoreLib/StoreLib.csproj", "StoreLib/"]
COPY ["StoreAPI/StoreAPI.csproj", "StoreAPI/"]
# PublishReadyToRun must be set at restore time too, so the crossgen2
# tool pack is available for the --no-restore publish below.
RUN dotnet restore "StoreAPI/StoreAPI.csproj" -r linux-x64 /p:PublishReadyToRun=true

# Build & publish.
# PERF: ReadyToRun pre-compiles IL to native code so the app boots much
# faster — critical on Render's free tier where every cold start is
# user-visible latency in the frontend.
COPY StoreLib/ StoreLib/
COPY StoreAPI/ StoreAPI/
WORKDIR /src/StoreAPI
RUN dotnet publish "StoreAPI.csproj" -c Release -o /app/publish --no-restore \
    -r linux-x64 --self-contained false \
    /p:UseAppHost=false /p:PublishReadyToRun=true

# ============================================
# Runtime stage
# ============================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Trust Microsoft's Windows Update root CAs. The FE3 endpoints that serve
# package downloads chain to Microsoft-internal roots ("Microsoft Update
# Secure Server CA") that Windows trusts but the Debian CA bundle does NOT
# — without these, every FE3 TLS handshake fails with
# AuthenticationException and /api/packages 502s on Linux hosts.
# The PEMs are committed in-repo (public root certs) so the build has no
# network dependency.
COPY certs/*.crt /usr/local/share/ca-certificates/
RUN update-ca-certificates

# Run as non-root for defense in depth. The .NET 8+ base images already
# ship a non-root `app` user — creating our own `groupadd -r app` collides
# with it and fails the build (exit code 9: group already exists).
COPY --from=build --chown=app:app /app/publish ./
USER app

# Render/PaaS provides PORT; default to 8080 locally.
ENV ASPNETCORE_URLS=http://+:${PORT:-8080}
ENV DOTNET_RUNNING_IN_CONTAINER=true
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget -q --spider http://127.0.0.1:${PORT:-8080}/health || exit 1

ENTRYPOINT ["dotnet", "StoreAPI.dll"]
