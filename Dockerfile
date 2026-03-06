# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

# Copy solution and project files
COPY ["StoreLib/StoreLib.csproj", "StoreLib/"]
COPY ["StoreAPI/StoreAPI.csproj", "StoreAPI/"]

# Restore dependencies
RUN dotnet restore "StoreAPI/StoreAPI.csproj"

# Copy everything else
COPY . .

# Build API
WORKDIR /src/StoreAPI
RUN dotnet publish "StoreAPI.csproj" -c Release -o /app/publish -p:SkipFrontendBuild=true

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Expose port (Render will use the PORT environment variable)
EXPOSE 8080

# Set ASP.NET Core to listen on the PORT environment variable
ENV ASPNETCORE_URLS=http://+:${PORT:-8080}

ENTRYPOINT ["dotnet", "StoreAPI.dll"]
