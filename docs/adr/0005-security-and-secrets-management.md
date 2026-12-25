# ADR-005: Apply Least-Privilege Access and Secure Configuration

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The platform uses multiple services and infrastructure components that require access to RabbitMQ, Azure Service Bus and SQL Server.

Using shared administrative credentials across all services would unnecessarily increase the impact of credential exposure.

Application secrets must also be kept out of source control, with separate approaches for local development and production environments.

## Decision

Apply separate service identities, restricted permissions and environment-appropriate secret management.

### Messaging security

**RabbitMQ**
- Administrative operations use a dedicated administrator identity.
- Event Ingestion API uses a publisher identity.
- Incident Processing Worker uses a consumer identity.
- Publisher and consumer permissions are restricted to their required exchanges, queues and topology operations.

**Azure Service Bus**
- The API requires message-sending permissions.
- The Worker requires message-receiving permissions.
- Production deployments should use Microsoft Entra ID and managed identities rather than shared connection-string credentials.
- Topic and subscription provisioning should use a separate administrative identity where practical.

### SQL Server

- Incident Query API uses the dedicated `incident_query_reader` login.
- The reader account receives SELECT permission on `dbo.Incidents`.
- The Worker uses a database identity with only the permissions required for incident processing.
- EF Core migrations are owned by the Incident Processing Worker.

### Secrets and local configuration

- .NET User Secrets store local application credentials and connection strings.
- A local `.env` file provides infrastructure configuration and development credentials.
- `.env` and generated local RabbitMQ definitions are excluded from source control.
- `.env.example` contains configuration placeholders, not actual credentials.
- SQL provisioning scripts avoid printing passwords and supply the SQL administrator password through the process environment.

User Secrets and `.env` are intended for local development, not production secret storage.

For cloud deployment, use an appropriate managed secrets service such as Azure Key Vault, together with managed identities where supported.

## Alternatives Considered

- **Shared administrative credentials:** Simplifies configuration but increases the impact of credential compromise.
- **Hardcoded credentials:** Exposes secrets in source code and version history.
- **Single database identity for all services:** Does not provide sufficient separation between read and write responsibilities.
- **Shared Azure Service Bus connection strings:** Reduces identity separation and makes credential rotation and access control harder.

## Consequences

### Benefits

- Reduces unnecessary access privileges.
- Limits the impact of compromised service credentials.
- Separates read, write and administrative responsibilities.
- Keeps local credentials outside source control.
- Establishes a foundation for managed identity and production secrets management.

### Trade-offs

- Requires additional identity and permission configuration.
- Credential provisioning and rotation require operational procedures.
- Local development configuration differs from production cloud configuration.
- Production Azure identity, RBAC and Key Vault integration still require cloud validation.
