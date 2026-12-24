
# ADR-005: Apply Least-Privilege Access and Secure Configuration

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The platform uses multiple services and infrastructure components that require access to RabbitMQ and SQL Server.

Using shared administrative credentials across all services would unnecessarily increase the impact of credential exposure.

Application secrets must also be kept out of source control.

## Decision

Apply separate service identities and restricted permissions.

### RabbitMQ

- Administrative operations use a dedicated administrator identity.
- Event Ingestion API uses the publisher identity.
- Incident Processing Worker uses the consumer identity.
- Publisher and consumer permissions are restricted to their required exchange and queue operations.

### SQL Server

- Incident Query API uses the dedicated `incident_query_reader` login.
- The reader account receives SELECT permission on `dbo.Incidents`.
- The Worker uses a write-capable database connection.
- Database schema migrations are owned by the Worker.

### Secrets and local configuration

- .NET User Secrets store local application credentials and connection strings.
- A local `.env` file provides infrastructure configuration.
- `.env` and generated local RabbitMQ definitions are excluded from source control.
- The SQL provisioning script avoids printing passwords and supplies the SQL administrator password through the process environment.

Production secret storage and rotation will be handled through an appropriate managed secrets service, such as Azure Key Vault, when cloud deployment is introduced.

## Alternatives Considered

- **Shared administrative credentials:** Simplifies configuration but increases the impact of credential compromise.
- **Hardcoded credentials:** Exposes secrets in source code and version history.
- **Single database identity for all services:** Does not provide sufficient separation between read and write responsibilities.

## Consequences

### Benefits

- Reduces unnecessary access privileges.
- Limits the impact of compromised service credentials.
- Keeps local credentials outside source control.
- Establishes a foundation for production secrets management.

### Trade-offs

- Requires additional identity and permission configuration.
- Credential provisioning and rotation require operational procedures.
- Local development configuration is different from the planned cloud deployment configuration.
