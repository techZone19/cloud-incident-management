namespace IncidentQuery.Api.Contracts;

public sealed record IncidentResponse(
    Guid Id,
    Guid EventId,
    string Source,
    string Severity,
    string Message,
    DateTimeOffset OccurredAtUtc);
