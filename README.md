# Cloud Incident Management

An event-driven cloud incident management platform built with **.NET 11, C#, MassTransit, RabbitMQ, Azure Service Bus, and SQL Server**.

The project demonstrates enterprise-oriented software engineering practices, including asynchronous event processing, reliable messaging, data persistence, CQRS-style separation, automated testing, security, and DevOps automation.

The platform includes a validated Azure deployment using AKS, Azure Service Bus, Azure SQL Database, Azure Managed Redis, Microsoft Entra ID workload identity, and Azure Key Vault. Application-level Prometheus metrics and Grafana Redis monitoring are implemented. Additional Azure-native monitoring integrations and AI-assisted incident analysis remain future enhancements.

## Project Overview

Cloud Incident Management receives operational events from applications and services, processes them asynchronously, persists incident information, and exposes APIs for querying incidents.

The solution is being developed incrementally, with an emphasis on practical enterprise architecture and operational concerns:

- Event-driven architecture and asynchronous communication
- Multi-transport messaging using MassTransit
- RabbitMQ and Azure Service Bus integration
- Service separation and independent deployment
- Reliable message processing and failure handling
- Idempotent event processing
- CQRS-style separation of read and write responsibilities
- Secure configuration and least-privilege access
- Automated unit and integration testing
- Containerization and CI/CD practices

## Current Architecture

The implemented end-to-end workflow is:

```mermaid
flowchart LR
    Client[Client / Application]
    Ingestion[Event Ingestion API]
    MT[MassTransit]
    RabbitMQ[RabbitMQ]
    ASB[Azure Service Bus]
    Worker[Incident Processing Worker]
    SQL[(SQL Server)]
    Query[Incident Query API]

    Client -->|Submit event| Ingestion
    Ingestion -->|IPublishEndpoint| MT
    MT -->|RabbitMQ transport| RabbitMQ
    MT -->|Azure Service Bus transport| ASB
    RabbitMQ -->|incidents.queue| Worker
    ASB -->|Topic / Subscription| Worker
    Worker -->|Persist incident| SQL
    Query -->|Read incidents| SQL
    Client -->|Query incidents| Query
```

RabbitMQ and Azure Service Bus are supported transports. The configured transport is used for a given application run or deployment.

MassTransit provides a consistent messaging programming model while keeping broker-specific configuration in the infrastructure layer.

Failed messages are handled through MassTransit's transport-specific error handling. See ADR-004 for the reliability and failure-handling decisions.

## Architecture Decision Records

The following records document key architectural decisions and their trade-offs:

- [ADR-001: Event-Driven Architecture for Incident Processing](docs/adr/0001-event-driven-architecture.md)
- [ADR-002: CQRS-Style Read/Write Separation](docs/adr/0002-cqrs-style-read-write-separation.md)
- [ADR-003: EF Core Without a Generic Repository](docs/adr/0003-ef-core-without-generic-repository.md)
- [ADR-004: Message Reliability and Failure Handling](docs/adr/0004-message-reliability-and-failure-handling.md)
- [ADR-005: Security and Secrets Management](docs/adr/0005-security-and-secrets-management.md)
- [ADR-006: Adopt MassTransit for Multi-Transport Messaging](docs/adr/0006-masstransit-messaging.md)

*The ADR-006 link assumes the file is saved using this filename.*

### Implemented Components

| Component | Responsibility | Status |
|---|---|---|
| Event Ingestion API | Receives operational events and publishes them through MassTransit | Implemented |
| MassTransit | Provides the messaging abstraction and consumer integration | Implemented |
| RabbitMQ | Provides asynchronous messaging and queue-based delivery | Implemented and integration-tested |
| Azure Service Bus | Provides topic/subscription-based messaging | Implemented, emulator-tested and validated in Azure |
| Incident Processing Worker | Consumes events, validates messages, handles failures, and persists incidents | Implemented |
| SQL Server | Stores persisted incident information | Implemented |
| Incident Query API | Provides read-only, paginated, and filtered incident queries | Implemented |

The platform has been deployed and functionally validated in Azure. The deployment includes Microsoft Entra ID authentication and application roles, AKS workload identity, Azure Service Bus, Azure SQL persistence, Azure Key Vault integration, and authenticated incident querying. Advanced AKS monitoring integrations are intentionally deferred; see the Azure deployment section below.

### CQRS-Style Separation

The application separates write processing from read/query responsibilities:

- The Event Ingestion API and Incident Processing Worker handle the write side.
- The Incident Query API handles the read side through a separate query service and read DbContext.
- The Query API uses a restricted SQL account with SELECT-only permissions.
- Both sides currently share the same SQL Server database and `dbo.Incidents` table.

This is a logical CQRS separation. Separate read and write databases, dedicated read projections, and event sourcing are not currently implemented.

## Key Engineering Features

### Event-driven processing

- MassTransit provides a consistent messaging abstraction.
- RabbitMQ and Azure Service Bus transports are supported.
- The API publishes `IncidentCreatedEvent` using `IPublishEndpoint`.
- The Worker consumes events using `IConsumer<IncidentCreatedEvent>`.
- RabbitMQ uses separate publisher and consumer identities.
- Azure Service Bus uses topic/subscription-based messaging.

### Reliability and resilience

- Bounded retries for transient processing failures.
- Retry only for `TransientIncidentProcessingException`.
- Three total attempts, with retry intervals of 1 and 2 seconds.
- Circuit breaker protects the Worker against repeated transient processing failures.
- Non-retryable and exhausted messages are handled through MassTransit's transport-specific error destinations.
- Database retry handling remains separate from messaging retry handling.
- Cancellation-aware processing.

### Idempotent persistence

- Unique Event ID constraint in SQL Server.
- Duplicate event handling to prevent repeated persistence.
- Consumer idempotency protects against duplicate message delivery.
- Transactional Outbox is deferred; see ADR-004.

### Incident querying

- Read-only database access for the Query API.
- Paginated incident retrieval.
- Optional severity filtering.
- Lookup by Event ID.
- Input validation and appropriate HTTP responses.

### Security and configuration

- Separate RabbitMQ publisher, consumer, and administrative identities.
- Restricted SQL permissions for the Query API.
- Local secrets managed through .NET User Secrets and environment configuration.
- Local environment files and generated configuration excluded from source control.
- - Azure security integration has been deployed and validated using Microsoft Entra ID, AKS workload identity, Azure Key Vault and scoped RBAC.
  - Azure APIs use Microsoft Entra ID JWT authentication and application roles (Incidents.Read and Incidents.Write).
  - AKS workloads authenticate to Azure services using federated workload identities, avoiding application-managed client secrets.
  - Azure Key Vault stores sensitive application configuration, including SQL connection strings.
  - Workload identities receive scoped RBAC permissions for their required Azure resources.
  - GitHub Actions uses OIDC authentication for Azure deployment.


## Azure Deployment and Validation

The platform was deployed to Microsoft Azure using Terraform, Docker containers, GitHub Actions and Azure Kubernetes Service (AKS).

### Deployed Azure services

| Azure service | Purpose |
|---|---|
| Azure Kubernetes Service (AKS) | Hosts the three application workloads |
| Azure Container Registry | Stores application container images |
| Azure Service Bus | Provides topic/subscription-based asynchronous messaging |
| Azure SQL Database | Persists incident information |
| Azure Key Vault | Stores application secrets and connection strings |
| Azure Managed Redis | Provides optional caching for incident queries |
| Log Analytics Workspace | Provides the foundation for Azure log collection |
| Application Insights | Provides the application monitoring resource |
| User-assigned managed identities | Enable secure workload authentication |

### Application workloads

The AKS cluster runs:

- Event Ingestion API
- Incident Processing Worker
- Incident Query API

The Worker database migration runs as a separate Kubernetes Job before application workloads are deployed. This prevents multiple application replicas from competing to apply schema migrations.

### Security implementation

- Microsoft Entra ID JWT authentication for API access.
- Application roles for read and write authorization.
- AKS workload identity with federated credentials.
- Azure RBAC for scoped resource access.
- Key Vault integration for sensitive configuration.
- GitHub Actions OIDC authentication for deployment.

### End-to-end validation

The Azure deployment was validated using a real incident event:

1. An authenticated request submitted an incident to Event Ingestion API.
2. The API published the event through Azure Service Bus.
3. The Incident Processing Worker consumed the message.
4. The Worker persisted the incident in Azure SQL Database.
5. The authenticated Incident Query API returned the persisted incident.

The write request returned HTTP 202 Accepted, and the authenticated query returned HTTP 200 OK.

### Redis caching

Incident Query uses Redis as an optional cache with SQL Server as the source of truth. If Redis is unavailable, the application can fall back to SQL Server.

### Deferred monitoring integrations

To control Azure consumption costs, the following integrations were intentionally deferred:

- AKS Container Insights log collection.
- Azure Monitor managed Prometheus collection.
- Azure Managed Grafana dashboards and additional alerting integrations.

Provisioning Log Analytics and Application Insights resources does not automatically enable AKS Container Insights or managed Prometheus collection.

These integrations remain possible future extensions and can be provisioned through Terraform when operational requirements justify the additional cost.

## API Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| POST | `/api/events` | Submit an operational event |
| GET | `/api/incidents` | Retrieve incidents with pagination and optional severity filtering |
| GET | `/api/incidents/{eventId}` | Retrieve an incident by Event ID |

The incident query endpoint supports parameters such as `page`, `pageSize`, and `severity`.



## Technology Stack

### Implemented and validated

- .NET 11 / C#
- ASP.NET Core Web API
- Entity Framework Core
- MassTransit 8.5.13
- RabbitMQ 4
- Azure Service Bus
- SQL Server 2022 and Azure SQL Database
- Redis and Azure Managed Redis
- Azure Kubernetes Service (AKS)
- Azure Container Registry
- Azure Key Vault
- Microsoft Entra ID and workload identity
- Terraform
- Docker and Docker Compose
- Kubernetes
- GitHub Actions with OIDC authentication
- Distributed trace-context propagation and correlation
- Prometheus metrics instrumentation and scraping
- Grafana dashboard for Redis cache monitoring
- xUnit
- SonarCloud and security scanning workflows

### Planned enhancements

- AKS Container Insights integration
- Azure Monitor managed Prometheus integration
- Azure Managed Grafana integration
- AI-assisted incident analysis
- Runbook and knowledge retrieval using RAG
- Automated incident notifications and incident lifecycle management

## Testing

The solution includes unit and integration tests covering:

- Event validation and application processing logic
- Transient processing failures and retry behaviour
- Message delivery through RabbitMQ
- Message delivery through Azure Service Bus Emulator
- SQL Server persistence and idempotency
- Incident querying, pagination, and filtering

### Messaging transport integration tests

The dedicated `Messaging.Transport.IntegrationTests` project validates both transports using the production MassTransit publisher and consumer implementations.

Each transport has two integration scenarios:

- `PublishAsync_ShouldDeliverIncidentToConsumer`
- `PublishAsync_ShouldRetryTransientFailures`

RabbitMQ tests run against a real local RabbitMQ broker. Azure Service Bus tests run against the Azure Service Bus Emulator.

Run the RabbitMQ integration tests:

```powershell
.\tests\Messaging.Transport.IntegrationTests\scripts\run-messaging-integration-tests.ps1 -Transport RabbitMQ
```

Run the Azure Service Bus integration tests:

```powershell
.\tests\Messaging.Transport.IntegrationTests\scripts\run-messaging-integration-tests.ps1 -Transport AzureServiceBus
```

The script loads the repository's root `.env` file on each execution. Ensure the corresponding broker is running and the required test settings are configured.

The emulator validates the Azure transport integration within its supported capabilities. It does not validate production Azure authentication, managed identity, RBAC, or networking.

### Run the full test suite

```powershell
dotnet test .\CloudIncidentManagement.slnx
```

Ensure required local integration-test dependencies and configuration are available before running the complete suite.

### Build the solution

```powershell
dotnet build .\CloudIncidentManagement.slnx -c Release
```


## Local Development

### Prerequisites

- .NET 11 SDK
- Docker Desktop with Docker Compose v2
- PowerShell
- SQL Server command-line utility (`sqlcmd`)
- Entity Framework Core CLI 11.0.1

Install EF Core tools if required:

```powershell
dotnet tool install --global dotnet-ef --version 11.0.1
```

The default local messaging transport is RabbitMQ. Azure Service Bus Emulator is covered separately by the messaging integration tests.

### 1. Configure environment variables

Create a local `.env` file:

```powershell
Copy-Item .env.example .env
```

Populate the values in `.env`. The configuration includes:

| Variable | Purpose |
|---|---|
| `RABBITMQ_ADMIN_USER` | RabbitMQ administrative identity |
| `RABBITMQ_ADMIN_PASSWORD` | RabbitMQ administrative password |
| `RABBITMQ_PUBLISHER_USER` | Event Ingestion API publisher identity |
| `RABBITMQ_PUBLISHER_PASSWORD` | Publisher password |
| `RABBITMQ_CONSUMER_USER` | Incident Processing Worker consumer identity |
| `RABBITMQ_CONSUMER_PASSWORD` | Consumer password |
| `MSSQL_SA_PASSWORD` | SQL Server administrative password |
| `INCIDENT_WORKER_DB_PASSWORD` | Worker SQL login password |
| `INCIDENT_QUERY_DB_PASSWORD` | Query API SQL login password |
| `SQLSERVER_HOST_PORT` | SQL Server host port |
| `EVENT_INGESTION_API_HOST_PORT` | Event Ingestion API host port |
| `INCIDENT_QUERY_API_HOST_PORT` | Incident Query API host port |
| `MESSAGING_TRANSPORT` | Default messaging transport (`RabbitMQ`) |

Use strong local passwords. Do not commit `.env`, User Secrets, or generated credentials.

### 2. Provision RabbitMQ

Generate the local RabbitMQ definitions:

```powershell
.\infrastructure\rabbitmq\provision-rabbitmq.ps1
```

This script validates the configuration, generates RabbitMQ-compatible password hashes, and creates the local definitions file.

### 3. Start infrastructure dependencies

Start RabbitMQ and SQL Server first:

```powershell
docker compose up -d rabbitmq sqlserver
```

Check their status:

```powershell
docker compose ps
```

Wait until both services are healthy before proceeding.

The local infrastructure includes:

| Service | Host address | Purpose |
|---|---|---|
| RabbitMQ | `localhost:5672` | AMQP messaging |
| RabbitMQ Management | `http://localhost:15672` | Broker administration |
| SQL Server | `localhost:1433` | Incident persistence |

The infrastructure uses persistent Docker volumes.

### 4. Configure database connection settings

The Incident Processing Worker owns the EF Core database migration.

For initial database creation and schema updates, configure the Worker's connection string with an administrative SQL account:

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=sa;Password=<MSSQL_SA_PASSWORD>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

Configure the Query API connection string so the provisioning script can determine its target database:

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentReadDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=incident_query_reader;Password=<query-reader-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentQuery\IncidentQuery.Api\IncidentQuery.Api.csproj
```

Use the same database name for both services.

### 5. Apply database migrations

Run the EF Core migration using the administrative connection configured above:

```powershell
dotnet ef database update `
    --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj `
    --startup-project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj `
    --context IncidentDbContext
```

This creates or updates the database schema.

Application runtime accounts should not be used to apply migrations.

### 6. Provision restricted SQL accounts

Provision the Worker's SQL account:

```powershell
.\infrastructure\sqlserver\provision-worker.ps1
```

The script provisions the `incident_worker` login using `INCIDENT_WORKER_DB_PASSWORD` from `.env`.

The Worker requires:

- SELECT on `dbo.Incidents` for duplicate-event checks.
- INSERT on `dbo.Incidents` for incident persistence.
- No UPDATE or DELETE permissions.

Provision the Query API's read-only account:

```powershell
.\infrastructure\sqlserver\provision-query-reader.ps1
```

The script:

- Reads the SQL administrator and Query API reader passwords from `.env`.
- Determines the database name from the Worker and Query API User Secrets.
- Verifies that both services target the same database.
- Creates or updates the `incident_query_reader` login and database user.
- Grants SELECT permission on `dbo.Incidents`.

The provisioning scripts are designed to be repeatable and do not print passwords.

After provisioning, replace the Worker's temporary administrative connection string with its restricted runtime connection:

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=incident_worker;Password=<worker-sql-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

The password must match `INCIDENT_WORKER_DB_PASSWORD` in `.env`.

The Query API connection string must use `incident_query_reader` and match `INCIDENT_QUERY_DB_PASSWORD`.

### 7. Run the application using Docker Compose

After infrastructure, schema, and SQL account provisioning are complete, validate the Compose configuration:

```powershell
docker compose config --quiet
```

Build and start all application services:

```powershell
docker compose up -d --build
```

Docker Compose starts:

| Container | Responsibility | Host access |
|---|---|---|
| `event-ingestion-api` | Receives events and publishes messages | `http://localhost:8081` |
| `incident-processing-worker` | Consumes messages and persists incidents | Internal worker |
| `incident-query-api` | Exposes incident query endpoints | `http://localhost:8082` |
| `rabbitmq` | Message broker | Ports 5672 and 15672 |
| `sqlserver` | Incident database | Port 1433 |

The API containers listen on port 8080 internally. The host ports are configurable through `.env`.

The Worker and APIs connect to infrastructure using Docker Compose service names such as `rabbitmq` and `sqlserver`, rather than `localhost`.

The Compose configuration supplies runtime credentials through environment variables. The application containers use separate RabbitMQ and SQL identities.

### 8. Verify the Dockerized application

Check container status:

```powershell
docker compose ps
```

Check the Event Ingestion API health endpoint:

```powershell
Invoke-RestMethod http://localhost:8081/health
```

Check the Incident Query API:

```powershell
Invoke-RestMethod http://localhost:8082/
```

Submit an event to `POST /api/events` using a valid `IncidentCreatedEvent` request body.

Then query the persisted incident:

```text
GET http://localhost:8082/api/incidents/{eventId}
```

The expected processing flow is:

```text
Client
  |
  v
Event Ingestion API
  |
  v
MassTransit Publisher
  |
  v
RabbitMQ
  |
  v
Incident Processing Worker
  |
  v
SQL Server
  |
  v
Incident Query API
```

Inspect application logs:

```powershell
docker compose logs -f event-ingestion-api
docker compose logs -f incident-processing-worker
docker compose logs -f incident-query-api
```

### 9. Alternative: Run services locally with .NET

Docker Compose can also be used only for infrastructure dependencies, while the application services run directly on the development machine.

This approach uses RabbitMQ and SQL Server in Docker, while the three .NET services run locally using `dotnet run`.

#### 9.1 Start infrastructure dependencies

Start RabbitMQ and SQL Server:

```powershell
docker compose up -d rabbitmq sqlserver
```

Ensure both containers are healthy before proceeding.

#### 9.2 Configure RabbitMQ credentials

Configure .NET User Secrets for the Event Ingestion API:

```powershell
dotnet user-secrets set "RabbitMQ:UserName" "incident_publisher" --project .\src\Services\EventIngestion\EventIngestion.Api\EventIngestion.Api.csproj

dotnet user-secrets set "RabbitMQ:Password" "<publisher-password>" --project .\src\Services\EventIngestion\EventIngestion.Api\EventIngestion.Api.csproj
```

Configure the Incident Processing Worker's RabbitMQ credentials:

```powershell
dotnet user-secrets set "RabbitMQ:UserName" "incident_consumer" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj

dotnet user-secrets set "RabbitMQ:Password" "<consumer-password>" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

The passwords must match the corresponding RabbitMQ credentials configured in `.env`.

#### 9.3 Configure SQL Server connection strings

Configure the Incident Processing Worker to use the restricted `incident_worker` SQL account:

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=incident_worker;Password=<worker-sql-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

Configure the Incident Query API to use the read-only `incident_query_reader` account:

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentReadDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=incident_query_reader;Password=<query-reader-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentQuery\IncidentQuery.Api\IncidentQuery.Api.csproj
```

The passwords must match `INCIDENT_WORKER_DB_PASSWORD` and `INCIDENT_QUERY_DB_PASSWORD` in `.env`, respectively.

Complete database migration and SQL account provisioning as described in steps 4–6 before running the application services.

The Worker uses SELECT and INSERT permissions, while the Query API has SELECT-only access.

#### 9.4 Run the application services

Start each service in a separate terminal.

**Event Ingestion API**

```powershell
dotnet run --project .\src\Services\EventIngestion\EventIngestion.Api\EventIngestion.Api.csproj
```

**Incident Processing Worker**

```powershell
dotnet run --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

**Incident Query API**

```powershell
dotnet run --project .\src\Services\IncidentQuery\IncidentQuery.Api\IncidentQuery.Api.csproj
```

#### 9.5 Access the services

When running the services locally with `dotnet run`, use the application URLs displayed in the terminal during startup. The actual ports are determined by the ASP.NET Core launch profiles and may differ from the Docker Compose host ports.

The following endpoints are available:

| Service | Endpoint |
|---|---|
| Event Ingestion API health | `<Event Ingestion API base URL>/health` |
| Incident Query API | `<Incident Query API base URL>/` |
| RabbitMQ Management | `http://localhost:15672` |

For local execution, the services connect to RabbitMQ and SQL Server through `localhost` and their configured host ports.

If you change `SQLSERVER_HOST_PORT` in `.env`, update the SQL Server host port in both application connection strings accordingly.

Keep all credentials in .NET User Secrets or local environment configuration. Never commit actual credentials.

```

## Roadmap

The core platform, distributed tracing, application metrics, Grafana dashboard, and Azure deployment baseline have been implemented and functionally validated.

Future enhancements include:

1. AKS Container Insights integration.
2. Azure Monitor managed Prometheus integration.
3. Azure Managed Grafana integration.
4. AI-assisted analysis of incidents, application logs, and pipeline failures.
5. Runbook and knowledge retrieval using RAG.
6. Automated incident notifications and incident lifecycle management.

Azure-native monitoring integrations are intentionally deferred to control monitoring ingestion and operational costs. Existing Prometheus instrumentation and Grafana monitoring remain implemented.



## Project Status

**Core implementation and Azure deployment baseline completed and functionally validated.**

The current implementation includes:

- Event ingestion through ASP.NET Core.
- Multi-transport messaging using MassTransit, RabbitMQ, and Azure Service Bus.
- Background processing and SQL Server persistence.
- Bounded retries, circuit-breaker protection, and idempotent processing.
- Incident querying through a separate read API.
- Redis cache-aside implementation with SQL fallback.
- Microsoft Entra ID authentication and role-based API authorization.
- AKS workload identity and Azure Key Vault integration.
- Terraform-based Azure infrastructure provisioning.
- GitHub Actions deployment workflow with database migration orchestration.
- Distributed trace-context propagation and correlation across application services and messaging.
- Prometheus metrics instrumentation, scraping configuration, and Redis cache monitoring.
- Grafana dashboard covering Redis cache hits, misses, and failures.
- Unit and integration testing, including messaging and Azure deployment validation.

Azure-native monitoring integrations, including Container Insights, managed Prometheus, and Azure Managed Grafana, remain deferred to control operational costs.

The Azure environment is intended for temporary validation. Terraform configuration, Kubernetes manifests, and deployment workflows are retained in the repository so the environment can be recreated when required.
