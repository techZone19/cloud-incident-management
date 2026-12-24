
# ADR-001: Adopt Event-Driven Architecture with RabbitMQ

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The platform receives operational events from applications and services. Processing these events synchronously within the ingestion API would couple event submission to downstream processing and database availability.

We need to separate event ingestion from incident processing so that each component can operate and scale independently.

## Decision

Adopt an event-driven architecture using RabbitMQ as the message broker.

The workflow is:

1. Event Ingestion API receives and publishes operational events.
2. RabbitMQ routes messages to the incident processing queue.
3. Incident Processing Worker consumes and processes messages asynchronously.
4. Successfully processed incidents are persisted in SQL Server.
5. Rejected messages are routed to a dead-letter queue.

The publisher and consumer use separate RabbitMQ identities with restricted permissions.

## Alternatives Considered

- **Synchronous HTTP communication:** Creates runtime coupling between ingestion and processing.
- **Direct database writes from the ingestion API:** Couples event ingestion to persistence and processing responsibilities.
- **Shared database polling:** Introduces polling overhead and tighter database coupling.

## Consequences

### Benefits

- Decouples ingestion from downstream processing.
- Allows independent deployment and scaling of services.
- Supports asynchronous processing and message buffering.
- Enables explicit failure handling and dead-letter processing.

### Trade-offs

- Introduces RabbitMQ as an additional infrastructure dependency.
- Processing is asynchronous, so an accepted event may not be immediately queryable.
- Consumers must handle possible duplicate deliveries.
- Broker availability, configuration, and monitoring become operational responsibilities.

A transactional outbox is not currently implemented and can be evaluated if future requirements introduce transactional database writes during event ingestion.
