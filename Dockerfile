# syntax=docker/dockerfile:1.7

# ============================================
# Build stage
# ============================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore deps with a small initial copy for layer caching.
COPY ["StoreLib/StoreLib.csproj", "StoreLib/"]
COPY ["StoreAPI/StoreAPI.csproj", "StoreAPI/"]
RUN dotnet restore "StoreAPI/StoreAPI.csproj"

# Build & publish.
COPY StoreLib/ StoreLib/
COPY StoreAPI/ StoreAPI/
WORKDIR /src/StoreAPI
RUN dotnet publish "StoreAPI.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ============================================
# Runtime stage
# ============================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Run as non-root for defense in depth.
RUN groupadd -r app && useradd -r -g app -d /app -s /sbin/nologin app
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
