
# ADR-004: Implement Bounded Retries, Idempotency and Dead-Letter Handling

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

Asynchronous message processing introduces failure scenarios such as temporary database unavailability, invalid messages, duplicate deliveries, and unexpected processing exceptions.

The system must distinguish recoverable failures from permanent failures without endlessly retrying messages that cannot succeed.

## Decision

Implement explicit failure classification and bounded retry handling in the Incident Processing Worker.

### Transient failures

- Retry only failures classified as transient.
- Allow up to three processing attempts.
- Apply delays of one second and two seconds between attempts.
- Respect cancellation during processing and retry delays.

### Permanent failures

- Invalid messages and known permanent processing failures are rejected without requeueing.
- Rejected messages are routed to the configured dead-letter queue.

### Unexpected failures

- Unexpected exceptions propagate to the consumer supervision mechanism.
- The delivery remains unacknowledged.
- When the consumer channel closes, RabbitMQ can requeue the unacknowledged delivery.

### Successful processing and idempotency

- A message is acknowledged after successful processing.
- SQL Server enforces a unique constraint on Event ID.
- Duplicate event processing is handled without creating duplicate incident records.

## Alternatives Considered

- **Unlimited retries:** Can repeatedly consume resources for messages that will never succeed.
- **Immediate dead-lettering for every failure:** Does not allow recovery from temporary failures.
- **No idempotency protection:** Risks duplicate database records when messages are redelivered.

## Consequences

### Benefits

- Temporary failures receive a bounded recovery opportunity.
- Permanent failures do not enter endless retry loops.
- Duplicate deliveries do not create duplicate incident records.
- Dead-letter queues isolate rejected messages for investigation.

### Trade-offs

- Retry delays increase processing latency during failures.
- Dead-letter messages require monitoring and an operational recovery process.
- Unexpected failures may be requeued and require additional investigation.
- Message delivery is not an exactly-once guarantee; idempotency protects the persistence operation.
