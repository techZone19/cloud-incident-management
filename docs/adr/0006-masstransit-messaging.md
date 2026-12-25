# ADR-0006: Adopt MassTransit for Multi-Transport Messaging

**Status:** Accepted — for this portfolio project
**Date:** 25 December 2026

## 1. Context

Cloud Incident Management requires asynchronous communication between the API and Worker services, with support for RabbitMQ and Azure Service Bus.

We need a consistent messaging model that avoids coupling application logic to a specific broker and provides common message-processing and resilience capabilities.

## 2. Decision

Adopt **MassTransit 8.5.13** with RabbitMQ and Azure Service Bus transports.

- Use `IPublishEndpoint` to publish events.
- Use `IConsumer<IncidentCreatedEvent>` to consume events.
- Keep the existing event contract unchanged.
- Keep transport-specific configuration in the infrastructure layer.
- Common MassTransit registration and shared transport configuration are encapsulated in the CloudIncidentManagement.Messaging building block. The API retains responsibility for publishing events, while the Worker owns consumer registration, receive endpoint configuration and message-processing middleware.

### Why MassTransit?

MassTransit provides a consistent messaging programming model, dependency injection integration, consumer lifecycle management, broker topology configuration, retry and circuit-breaker middleware.

This reduces the need to implement and maintain separate messaging infrastructure for each broker.

### Alternatives considered

| Option | Trade-off |
|---|---|
| Native broker SDKs | More direct broker control, but require separate implementations and infrastructure logic. |
| Custom abstraction | Full control, but we would own messaging lifecycle, retries and error handling. |
| MassTransit | Common programming model and built-in messaging capabilities, at the cost of an additional framework dependency. |

MassTransit was selected because it provides the capabilities required by both transports without coupling application-level messaging logic to either broker.

## 3. Version and licensing decision

We selected **MassTransit 8.5.13 instead of v9** because:

- v8 remains free and open source under its existing licensing terms.
- v9 requires a commercial licence and runtime licence-key configuration.
- Avoiding an additional licensing dependency is preferable for this portfolio project.

**Accepted limitation:** MassTransit v8 support ends on 31 December 2026. This is a project-specific learning and portfolio decision, not a recommendation for a new production system. Before production adoption, evaluate a commercially licensed supported version or an alternative.

## 4. Resilience and persistence

- Retry `TransientIncidentProcessingException` after 1 and 2 seconds, allowing three total attempts.
- Use a circuit breaker to protect the Worker against repeated transient processing failures.
- Retain existing SQL Server persistence and consumer idempotency.
- Keep database retry handling separate from messaging retry handling.

Detailed messaging reliability and failure-handling decisions are documented in [ADR-0004](0004-message-reliability-and-failure-handling.md).

**Transactional Outbox is deferred.**

The current workflow is API → broker → Worker → SQL Server. No current service needs to atomically commit a database business change and publish a corresponding outgoing event.

An Outbox would address that dual-write consistency problem, but is outside the current migration scope. Revisit it if a future workflow requires atomic database updates and event publication.

Consumer idempotency remains necessary because duplicate message delivery is possible; it complements rather than replaces Outbox guarantees.

## 5. Testing strategy

- Unit tests validate application processing logic independently of the broker.
- RabbitMQ integration tests use the production MassTransit publisher and consumer implementations to validate message delivery and retry behaviour against a real RabbitMQ broker.
- Azure Service Bus Emulator integration tests use the production MassTransit publisher and consumer implementations to validate topic/subscription delivery and retry behaviour within the emulator's supported capabilities.
- Future cloud integration tests will validate real Azure authentication, managed identity, RBAC and networking.

Emulator tests do not establish that production Azure identity and networking have been validated.

## 6. Consequences

**Benefits**
- Consistent messaging across RabbitMQ and Azure Service Bus.
- Reduced broker-specific application code.
- Centralised retry and circuit-breaker configuration.
- Real broker integration testing.

**Trade-offs**
- Additional framework dependency and conventions.
- Broker-specific topology and operational configuration remain necessary.
- v8 has a limited support lifecycle.
- Production Azure integration remains to be validated.

## References

- [MassTransit licensing](https://massient.com/legal)
- [MassTransit upgrade history](https://masstransit.massient.com/reference/upgrade-history)
- [MassTransit v9 licence configuration](https://masstransit.massient.com/configuration/license)
