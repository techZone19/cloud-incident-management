# Cloud Incident Management

An event-driven cloud incident management platform built with **.NET 11, C#, RabbitMQ, and SQL Server**.

The project demonstrates enterprise-oriented software engineering practices, including asynchronous event processing, reliable messaging, data persistence, CQRS-style separation, automated testing, and DevOps automation.

The longer-term goal is to extend the platform with Azure cloud services, observability, and AI-assisted incident analysis.

## Project Overview

Cloud Incident Management receives operational events from applications and services, processes them asynchronously, persists incident information, and exposes APIs for querying incidents.

The solution is being developed incrementally, with an emphasis on practical enterprise architecture and operational concerns:

- Event-driven architecture and asynchronous communication
- Service separation and independent deployment
- Reliable message processing and failure handling
- Idempotent event processing
- CQRS-style separation of write and read responsibilities
- Secure configuration and least-privilege access
- Automated unit and integration testing
- Containerization and CI/CD practices

## Current Architecture

The implemented end-to-end workflow is:

```mermaid
flowchart LR
    Client[Client / Application]
    Ingestion[Event Ingestion API]
    RabbitMQ[RabbitMQ]
    Worker[Incident Processing Worker]
    SQL[(SQL Server)]
    Query[Incident Query API]
    DLQ[Dead Letter Queue]

    Client -->|Submit event| Ingestion
    Ingestion -->|Publish event| RabbitMQ
    RabbitMQ -->|incidents.queue| Worker
    RabbitMQ -->|Rejected messages| DLQ
    Worker -->|Persist incident| SQL
    Query -->|Read incidents| SQL
    Client -->|Query incidents| Query
```
## Architecture Decision Records

The following records document key architectural decisions and their trade-offs:

- [ADR-001: Event-Driven Architecture with RabbitMQ](docs/adr/0001-event-driven-architecture.md)
- [ADR-002: CQRS-Style Read/Write Separation](docs/adr/0002-cqrs-style-read-write-separation.md)
- [ADR-003: EF Core Without a Generic Repository](docs/adr/0003-ef-core-without-generic-repository.md)
- [ADR-004: Message Reliability and Failure Handling](docs/adr/0004-message-reliability-and-failure-handling.md)
- [ADR-005: Security and Secrets Management](docs/adr/0005-security-and-secrets-management.md)

### Implemented Components

| Component | Responsibility | Status |
|---|---|---|
| Event Ingestion API | Receives operational events and publishes them to RabbitMQ | Implemented |
| RabbitMQ | Provides asynchronous messaging, queues, and dead-letter handling | Implemented |
| Incident Processing Worker | Consumes events, validates messages, handles failures, and persists incidents | Implemented |
| SQL Server | Stores persisted incident information | Implemented |
| Incident Query API | Provides read-only, paginated, and filtered incident queries | Implemented |

### CQRS-Style Separation

The application separates write processing from read/query responsibilities:

- The Event Ingestion API and Incident Processing Worker handle the write side.
- The Incident Query API handles the read side using a dedicated read model.
- The Query API uses a restricted SQL account with SELECT-only permissions.
- Both sides currently share the same SQL Server database and incidents table.

This is a logical CQRS separation. Separate read and write databases, dedicated read projections, and event sourcing are not currently implemented.

## Key Engineering Features

### Event-driven processing

- RabbitMQ exchange and queue-based messaging.
- Separate publisher and consumer identities.
- Asynchronous processing outside the ingestion API request.
- Dedicated dead-letter queue for rejected messages.

### Reliability and resilience

- Bounded retries for transient processing failures.
- Separate handling for transient and permanent failures.
- Invalid and permanently failed messages are rejected rather than repeatedly retried.
- Dead-letter handling for rejected and exhausted messages.
- Cancellation-aware processing.

### Idempotent persistence

- Unique Event ID constraint in SQL Server.
- Duplicate event handling to prevent repeated persistence.
- Database integration tests covering duplicate processing scenarios.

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
- RabbitMQ 4
- SQL Server 2022
- Docker and Docker Compose
- GitHub Actions
- xUnit
- SonarCloud and security scanning workflows

### Planned technologies and capabilities

- **Azure:** App Services, Azure Functions, Azure Container Registry, AKS, Key Vault, and Application Insights
- **Container orchestration:** Kubernetes
- **Infrastructure as Code:** Terraform
- **Observability:** OpenTelemetry, Prometheus, and Grafana
- **Centralized logging:** Elasticsearch
- **AI-assisted incident analysis:** Analysis of incidents, application logs, and pipeline failures
- **Knowledge retrieval:** Runbook retrieval and Retrieval-Augmented Generation (RAG)
- **Incident lifecycle:** Automated notifications and incident management workflows

## Testing

The solution includes unit and integration tests covering:

- Event validation and message handling
- Transient and permanent processing failures
- Retry behavior and dead-letter handling
- RabbitMQ integration
- SQL Server persistence and idempotency
- Incident querying, pagination, and filtering

Run the full test suite:

```powershell
dotnet test .\CloudIncidentManagement.slnx
```

Build the solution in Release configuration:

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

### 1. Configure environment variables

Create a local `.env` file using the example template:

```powershell
Copy-Item .env.example .env
```

Populate the required values:

- RabbitMQ administrator, publisher, and consumer passwords
- SQL Server administrator password
- Query API database reader password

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
2. Kubernetes-based deployment and orchestration with AKS.
3. Infrastructure provisioning using Terraform.
4. Distributed tracing, metrics, and centralized observability.
5. AI-assisted analysis of incidents, logs, and pipeline failures.
6. Runbook and knowledge retrieval using RAG.
7. Automated incident notifications and lifecycle management.

## Project Status

**Active development — core event processing workflow implemented.**

The current implementation includes event ingestion, asynchronous messaging, background processing, SQL Server persistence, reliability patterns, and incident querying.

Cloud deployment, advanced observability, and AI-assisted capabilities remain part of the roadmap.
