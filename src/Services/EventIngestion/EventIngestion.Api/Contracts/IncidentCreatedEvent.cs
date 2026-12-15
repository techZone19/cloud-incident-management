using System;

namespace EventIngestion.Api.Contracts;

public sealed record IncidentCreatedEvent(
    Guid EventId,
    string Source,
    string Severity,
    string Message,
    DateTimeOffset OccurredAtUtc);
