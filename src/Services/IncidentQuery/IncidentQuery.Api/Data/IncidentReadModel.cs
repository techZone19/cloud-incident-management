namespace IncidentQuery.Api.Data;

public sealed class IncidentReadModel
{
    public Guid Id { get; set; }

    public Guid EventId { get; set; }

    public required string Source { get; set; }

    public required string Severity { get; set; }

    public required string Message { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }
}
