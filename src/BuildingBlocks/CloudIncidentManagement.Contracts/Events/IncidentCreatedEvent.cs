using System;

namespace CloudIncidentManagement.Contracts.Events;

public sealed record IncidentCreatedEvent(
    Guid EventId,
    string Source,
    string Severity,
    string Message,
    DateTimeOffset OccurredAtUtc);
