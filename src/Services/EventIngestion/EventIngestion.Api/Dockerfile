
# Stage 1: Build and publish the application
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build

WORKDIR /src

# Copy the repository source code
COPY . .

# Restore dependencies
RUN dotnet restore "src/Services/EventIngestion/EventIngestion.Api/EventIngestion.Api.csproj"

# Publish the application
RUN dotnet publish "src/Services/EventIngestion/EventIngestion.Api/EventIngestion.Api.csproj" \
    --configuration Release \
    --output /app/publish \
    --no-restore \
    /p:UseAppHost=false


# Stage 2: Create the lightweight runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final

WORKDIR /app

# Configure the HTTP port
ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

# Install curl for container health checks
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

# Run as a non-root user
USER $APP_UID

# Copy published output from the build stage
COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "EventIngestion.Api.dll"]
