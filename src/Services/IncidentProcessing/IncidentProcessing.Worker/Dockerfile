
# Stage 1: Build and publish the worker
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build

WORKDIR /src

COPY . .

RUN dotnet restore "src/Services/IncidentProcessing/IncidentProcessing.Worker/IncidentProcessing.Worker.csproj"

RUN dotnet publish "src/Services/IncidentProcessing/IncidentProcessing.Worker/IncidentProcessing.Worker.csproj" \
    --configuration Release \
    --output /app/publish \
    --no-restore \
    /p:UseAppHost=false


# Stage 2: Runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final

WORKDIR /app

# Install curl for container health checks
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

USER $APP_UID

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "IncidentProcessing.Worker.dll"]
