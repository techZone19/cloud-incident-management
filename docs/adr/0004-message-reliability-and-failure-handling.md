# ADR-004: Implement Message Reliability and Failure Handling

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

Asynchronous message processing introduces failure scenarios such as temporary database unavailability, invalid messages, duplicate deliveries and unexpected processing exceptions.

The system must distinguish recoverable failures from permanent failures while preventing endless retries and duplicate business operations.

## Decision

Use MassTransit middleware and SQL Server idempotency to implement bounded retries, circuit breaking and failure handling in the Incident Processing Worker.

### Transient failures

- Retry only failures classified as `TransientIncidentProcessingException`.
- Allow three total processing attempts.
- Apply retry delays of one second and two seconds.
- Respect cancellation during message processing and retry delays.

### Circuit breaker

Configure a circuit breaker in the Worker to protect message processing against repeated transient failures.

The configuration uses a one-minute tracking period, a 15% failure threshold, a minimum of 10 active calls and a five-minute reset interval.

### Permanent and unexpected failures

- Exceptions not classified as transient are not retried by the configured retry policy.
- Messages that exhaust retries or fail with non-retryable exceptions are moved to MassTransit's transport-specific error destination.
- RabbitMQ uses MassTransit's standard `_error` queue convention.
- Broker-specific dead-letter handling remains a transport-level concern.

MassTransit manages message acknowledgement and settlement. Unexpected application exceptions do not rely on manually closing the RabbitMQ consumer channel to trigger requeueing.

### Successful processing and idempotency

- Successful processing completes the message delivery.
- SQL Server enforces a unique constraint on Event ID.
- Duplicate event processing is handled without creating duplicate incident records.

### Transactional Outbox

The Transactional Outbox is deferred.

The current workflow separates event publication from incident persistence: the API publishes the event, and the Worker persists it. No current service needs to atomically commit a database change and publish a corresponding outgoing event.

Reconsider Outbox if a future workflow introduces this dual-write requirement.

## Alternatives Considered

- **Unlimited retries:** Can repeatedly consume resources for messages that will never succeed.
- **Immediate error handling for every failure:** Does not allow recovery from temporary failures.
- **No idempotency protection:** Risks duplicate database records when messages are redelivered.
- **Manual retry and acknowledgement management:** Adds custom infrastructure that MassTransit already provides.

## Consequences

### Benefits

- Temporary failures receive a bounded recovery opportunity.
- Non-retryable and exhausted messages are isolated for investigation.
- Circuit breaking helps protect processing during repeated transient failures.
- Duplicate deliveries do not create duplicate incident records.
- Messaging reliability is managed consistently across supported transports.

### Trade-offs

- Retry delays increase processing latency during failures.
- Error destinations require monitoring and an operational recovery process.
- Circuit-breaker activation can temporarily interrupt processing.
- Message delivery is not an exactly-once guarantee; idempotency protects database persistence.
- Transactional Outbox consistency guarantees are not currently implemented.
