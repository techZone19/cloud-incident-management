# ADR-001: Adopt Event-Driven Architecture for Incident Processing

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The platform receives operational events from applications and services. Processing these events synchronously within the ingestion API would couple event submission to downstream processing and database availability.

We need to separate event ingestion from incident processing so that each component can operate, deploy and scale independently.

## Decision

Adopt an event-driven architecture using asynchronous messaging between the Event Ingestion API and Incident Processing Worker.

The architecture supports RabbitMQ and Azure Service Bus as messaging transports, with MassTransit providing a consistent messaging abstraction.

The workflow is:

1. Event Ingestion API receives an operational event and publishes an `IncidentCreatedEvent`.
2. The configured message broker delivers the event to the Incident Processing Worker.
3. The Worker consumes and processes the event asynchronously.
4. Successfully processed incidents are persisted in SQL Server.
5. Failed messages follow the configured retry and broker-specific error/dead-letter handling.

## Alternatives Considered

- **Synchronous HTTP communication:** Creates runtime coupling between ingestion and processing.
- **Direct database writes from the ingestion API:** Couples event ingestion to persistence and processing responsibilities.
- **Shared database polling:** Introduces polling overhead and tighter database coupling.

## Consequences

### Benefits

- Decouples ingestion from downstream processing.
- Enables independent deployment and scaling of services.
- Supports asynchronous processing and message buffering.
- Allows different messaging transports without changing application-level event processing logic.
- Provides resilience through broker-based delivery and failure handling.

### Trade-offs

- Introduces messaging infrastructure as an additional operational dependency.
- Processing is asynchronous, so an accepted event may not be immediately queryable.
- Consumers must handle possible duplicate deliveries.
- Broker availability, configuration, security and monitoring become operational responsibilities.

**Related decisions:** ADR-004 covers message reliability and failure handling. ADR-005 covers security and secrets management. ADR-006 records the MassTransit framework and transport selection.
