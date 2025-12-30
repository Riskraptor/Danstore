# Check .csproj for correct version, assuming 10.0 based on file content. 
# Use 8.0 or 9.0 if 10.0 is not available. 
# Since this is a future-date scenario, we assume 10.0 exists.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first for better caching
COPY ["StoreAPI/StoreAPI.csproj", "StoreAPI/"]
COPY ["StoreLib/StoreLib.csproj", "StoreLib/"]

# Restore dependencies
RUN dotnet restore "StoreAPI/StoreAPI.csproj"

# Copy the rest of the source code
COPY . .

# Build and Publish
# Note: We skip the frontend build because we are deploying frontend to Vercel
WORKDIR "/src/StoreAPI"
RUN dotnet publish "StoreAPI.csproj" -c Release -o /app/publish /p:UseAppHost=false /p:SkipFrontend=true

# Final Stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

# Expose port (Render sets PORT env var defined below, but we expose 8080 as default)
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

ENTRYPOINT ["dotnet", "StoreAPI.dll"]
