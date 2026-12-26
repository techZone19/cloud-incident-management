
# Stage 1: Build and publish the application
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build

WORKDIR /src

COPY . .

RUN dotnet restore "src/Services/IncidentQuery/IncidentQuery.Api/IncidentQuery.Api.csproj"

RUN dotnet publish "src/Services/IncidentQuery/IncidentQuery.Api/IncidentQuery.Api.csproj" \
    --configuration Release \
    --output /app/publish \
    --no-restore \
    /p:UseAppHost=false


# Stage 2: Runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final

WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

USER $APP_UID

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "IncidentQuery.Api.dll"]
