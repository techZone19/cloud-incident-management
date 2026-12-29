
# Stage 1: Build and publish the worker
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build

WORKDIR /src

# Copy repository source code, including project references
COPY . .

# Restore dependencies
RUN dotnet restore "src/Services/IncidentProcessing/IncidentProcessing.Worker/IncidentProcessing.Worker.csproj"

# Publish the worker
RUN dotnet publish "src/Services/IncidentProcessing/IncidentProcessing.Worker/IncidentProcessing.Worker.csproj" \
    --configuration Release \
    --output /app/publish \
    --no-restore \
    /p:UseAppHost=false

# Stage 2: Runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final

WORKDIR /app

# Configure HTTP port for health endpoints
ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

# Install curl for container health checks
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

# Run as the non-root user provided by the .NET image
USER $APP_UID

# Copy published output
COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "IncidentProcessing.Worker.dll"]
