namespace IncidentProcessing.Worker.Persistence.Entities;

public sealed class Incident
{
    public Guid Id { get; set; }

    public Guid EventId { get; set; }

    public required string Source { get; set; }

    public required string Severity { get; set; }

    public required string Message { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }
}
