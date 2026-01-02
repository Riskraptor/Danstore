# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build

# Install Node.js for frontend build
RUN curl -fsSL https://deb.nodesource.com/setup_20.x | bash - && \
    apt-get install -y nodejs

WORKDIR /src

# Copy solution and project files
COPY ["StoreLib/StoreLib.csproj", "StoreLib/"]
COPY ["StoreAPI/StoreAPI.csproj", "StoreAPI/"]
COPY ["StoreWeb/package*.json", "StoreWeb/"]

# Restore dependencies
RUN dotnet restore "StoreAPI/StoreAPI.csproj"
RUN cd StoreWeb && npm install

# Copy everything else
COPY . .

# Build frontend
WORKDIR /src/StoreWeb
RUN npm run build

# Build API
WORKDIR /src/StoreAPI
RUN dotnet publish "StoreAPI.csproj" -c Release -o /app/publish -p:SkipFrontendBuild=true

# Copy frontend build to wwwroot
RUN cp -r /src/StoreWeb/dist/* /app/publish/wwwroot/

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Expose port (Render will use the PORT environment variable)
EXPOSE 8080

# Set ASP.NET Core to listen on the PORT environment variable
ENV ASPNETCORE_URLS=http://+:${PORT:-8080}

ENTRYPOINT ["dotnet", "StoreAPI.dll"]
