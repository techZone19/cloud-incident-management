# ADR-003: Use EF Core Directly Without a Generic Repository

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The application uses Entity Framework Core for SQL Server persistence and incident querying.

A generic repository abstraction is often introduced to hide persistence implementation details. However, EF Core already provides repository-like functionality through `DbSet` and unit-of-work functionality through `DbContext`.

Introducing another generic abstraction could duplicate existing functionality without providing meaningful domain value.

## Decision

Use EF Core directly rather than introducing a generic repository layer.

- The Incident Processing Worker uses `IDbContextFactory<IncidentDbContext>` to create a separate database context for each processing operation.
- SQL persistence logic is encapsulated in `SqlIncidentProcessor`.
- The Incident Query API uses its own `IncidentReadDbContext` and query service.
- EF Core migrations are owned by the Incident Processing Worker.

Persistence-specific behaviour remains within the appropriate service boundaries.

## Alternatives Considered

- **Generic repository:** Adds another abstraction over EF Core and may unnecessarily restrict access to EF Core query capabilities.
- **Repository per aggregate:** Could be useful if domain-specific persistence behaviour becomes more complex.
- **Direct EF Core access throughout the application:** Simpler, but risks spreading persistence logic across unrelated components.

## Consequences

### Benefits

- Avoids unnecessary abstraction and duplicated functionality.
- Keeps persistence operations explicit and encapsulated.
- Uses EF Core capabilities directly.
- Reduces maintenance overhead.

### Trade-offs

- Application persistence code is coupled to EF Core.
- Unit and integration tests must account for EF Core behaviour.
- A persistence abstraction may need to be introduced if a genuine domain or infrastructure requirement emerges.

A repository abstraction may be reconsidered when it provides a concrete architectural benefit rather than being introduced as a default pattern.
