# Cloud Incident Management

An event-driven cloud incident management platform built with **.NET 11, C#, MassTransit, RabbitMQ, Azure Service Bus, and SQL Server**.

The project demonstrates enterprise-oriented software engineering practices, including asynchronous event processing, reliable messaging, data persistence, CQRS-style separation, automated testing, security, and DevOps automation.

The longer-term goal is to extend the platform with Azure cloud deployment, observability, and AI-assisted incident analysis.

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
| Azure Service Bus | Provides topic/subscription-based messaging | Implemented and emulator-tested |
| Incident Processing Worker | Consumes events, validates messages, handles failures, and persists incidents | Implemented |
| SQL Server | Stores persisted incident information | Implemented |
| Incident Query API | Provides read-only, paginated, and filtered incident queries | Implemented |

Real Azure cloud authentication, managed identity, RBAC, and networking validation remain outstanding.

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
- Production Azure integration is intended to use Microsoft Entra ID, managed identities, and Azure Key Vault.

## API Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| POST | `/api/events` | Submit an operational event |
| GET | `/api/incidents` | Retrieve incidents with pagination and optional severity filtering |
| GET | `/api/incidents/{eventId}` | Retrieve an incident by Event ID |

The incident query endpoint supports parameters such as `page`, `pageSize`, and `severity`.

## Technology Stack

### Currently implemented

- .NET 11 / C#
- ASP.NET Core Web API
- Entity Framework Core
- MassTransit 8.5.13
- RabbitMQ 4
- Azure Service Bus transport (emulator-tested)
- SQL Server 2022
- Docker and Docker Compose
- GitHub Actions
- xUnit
- SonarCloud and security scanning workflows

### Planned technologies and capabilities

- **Azure cloud deployment:** App Services, Azure Functions, Azure Container Registry, AKS, Key Vault, and Application Insights
- **Azure integration:** Real Azure Service Bus namespace, managed identity, RBAC, and cloud networking validation
- **Container orchestration:** Kubernetes
- **Infrastructure as Code:** Terraform
- **Observability:** OpenTelemetry, Prometheus, and Grafana
- **Centralized logging:** Elasticsearch
- **AI-assisted incident analysis:** Analysis of incidents, application logs, and pipeline failures
- **Knowledge retrieval:** Runbook retrieval and Retrieval-Augmented Generation (RAG)
- **Incident lifecycle:** Automated notifications and incident management workflows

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
- Docker Desktop
- PowerShell
- SQL Server command-line utility (`sqlcmd`)
- Entity Framework Core CLI 11.0.1

Install EF Core tools if required:

```powershell
dotnet tool install --global dotnet-ef --version 11.0.1
```

The following application setup uses RabbitMQ as the local development transport. The Azure Service Bus transport is covered separately by the emulator integration tests.

### 1. Configure environment variables

Create a local `.env` file using the example template:

```powershell
Copy-Item .env.example .env
```

Populate the required values:

- RabbitMQ administrator, publisher, and consumer passwords
- SQL Server administrator password
- Query API database reader password
- RabbitMQ integration-test credentials and Azure Service Bus Emulator settings, if running transport integration tests

Do not commit `.env` or any actual credentials.

### 2. Provision RabbitMQ

Generate the local RabbitMQ definitions:

```powershell
.\infrastructure\rabbitmq\provision-rabbitmq.ps1
```

This script validates the configuration, generates RabbitMQ-compatible password hashes, and creates the local definitions file.

### 3. Start infrastructure dependencies

```powershell
docker compose up -d
```

Docker Compose starts:

- RabbitMQ 4 with management interface
- SQL Server 2022 Developer Edition

The infrastructure services use persistent Docker volumes.

### 4. Configure application User Secrets

The projects already have User Secrets configured. Run the following commands from the repository root, replacing the password placeholders with your local credentials.

**Event Ingestion API — RabbitMQ publisher**

```powershell
dotnet user-secrets set "RabbitMQ:UserName" "incident_publisher" --project .\src\Services\EventIngestion\EventIngestion.Api\EventIngestion.Api.csproj

dotnet user-secrets set "RabbitMQ:Password" "<publisher-password>" --project .\src\Services\EventIngestion\EventIngestion.Api\EventIngestion.Api.csproj
```

**Incident Processing Worker — RabbitMQ consumer and SQL writer**

```powershell
dotnet user-secrets set "RabbitMQ:UserName" "incident_consumer" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj

dotnet user-secrets set "RabbitMQ:Password" "<consumer-password>" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj

dotnet user-secrets set "ConnectionStrings:IncidentDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=<worker-sql-user>;Password=<worker-sql-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj
```

**Incident Query API — read-only SQL account**

```powershell
dotnet user-secrets set "ConnectionStrings:IncidentReadDatabase" "Server=127.0.0.1,1433;Database=CloudIncidentManagement;User Id=incident_query_reader;Password=<query-reader-password>;Encrypt=True;TrustServerCertificate=True" --project .\src\Services\IncidentQuery\IncidentQuery.Api\IncidentQuery.Api.csproj
```

The Query API password must match `INCIDENT_QUERY_DB_PASSWORD` in the local `.env` file.

Use a SQL account with the required write permissions for the Worker. The Query API must use the restricted `incident_query_reader` account.

If you configure a different SQL Server host port, update the connection strings accordingly.

Keep User Secrets and `.env` local. Never commit actual credentials.

### 5. Apply database migrations

The Incident Processing Worker owns the EF Core database migration.

Run:

```powershell
dotnet ef database update `
    --project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj `
    --startup-project .\src\Services\IncidentProcessing\IncidentProcessing.Worker\IncidentProcessing.Worker.csproj `
    --context IncidentDbContext
```

This creates or updates the database schema.

### 6. Provision the Query API read-only account

After configuring the Worker and Query API connection strings and applying the migration, run:

```powershell
.\infrastructure\sqlserver\provision-query-reader.ps1
```

The script:

- Reads the SQL administrator and Query API reader passwords from `.env`.
- Determines the database name from the Worker and Query API User Secrets.
- Verifies that both services target the same database.
- Creates or updates the `incident_query_reader` SQL login and database user.
- Grants SELECT permission on `dbo.Incidents`.

The script is designed to be repeatable and does not print passwords.

### 7. Run the application services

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

## Roadmap

The project is being developed incrementally.

Planned enhancements include:

1. Cloud deployment using Azure services.
2. Real Azure Service Bus integration with managed identity and RBAC validation.
3. Kubernetes-based deployment and orchestration with AKS.
4. Infrastructure provisioning using Terraform.
5. Distributed tracing, metrics, and centralized observability.
6. AI-assisted analysis of incidents, logs, and pipeline failures.
7. Runbook and knowledge retrieval using RAG.
8. Automated incident notifications and lifecycle management.

## Project Status

**Active development — core event processing workflow implemented.**

The current implementation includes:

- Event ingestion through ASP.NET Core.
- Multi-transport messaging using MassTransit, RabbitMQ, and Azure Service Bus.
- Background processing and SQL Server persistence.
- Bounded retries, circuit-breaker protection, and idempotent processing.
- Incident querying through a separate read API.
- Unit tests and broker integration tests against RabbitMQ and Azure Service Bus Emulator.

Real Azure cloud authentication and networking, cloud deployment, advanced observability, and AI-assisted capabilities remain part of the roadmap.
