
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
FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final

WORKDIR /app

USER $APP_UID

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "IncidentProcessing.Worker.dll"]
