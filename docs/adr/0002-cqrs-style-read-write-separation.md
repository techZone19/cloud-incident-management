# ADR-002: Separate Read and Write Responsibilities

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The platform has different responsibilities for processing incoming incidents and retrieving incident information.

Combining these responsibilities in a single service would increase coupling between write processing and read/query operations.

## Decision

Adopt logical CQRS-style separation between write and read responsibilities while retaining a shared SQL Server database.

### Write side

- Event Ingestion API receives operational events and publishes `IncidentCreatedEvent`.
- Incident Processing Worker consumes messages.
- Worker validates and persists incidents using EF Core.

### Read side

- Incident Query API provides read-only access to incident information.
- Queries support pagination, severity filtering and lookup by Event ID.
- Query API uses a dedicated SQL login with SELECT-only permissions on `dbo.Incidents`.

Both sides currently access the same SQL Server database and incidents table. No separate read database or read model is introduced.

## Alternatives Considered

- **Single service for reads and writes:** Simpler initially, but creates stronger coupling between processing and querying.
- **Separate read and write databases:** Provides greater independence but introduces data synchronization and consistency complexity.
- **Event sourcing:** Provides an event history as the source of truth but adds complexity that is not currently required.

## Consequences

### Benefits

- Separates processing and querying responsibilities.
- Allows independent API development, deployment and scaling.
- Enables restricted read-only database access.
- Provides a foundation for evolving towards independently scaled read models if future requirements justify it.

### Trade-offs

- Both sides share database availability and capacity.
- The read side remains coupled to the existing database schema.
- Independent read databases, projections and event-sourced storage are not implemented.

This is logical CQRS-style separation, not a fully distributed CQRS or event-sourcing implementation.
