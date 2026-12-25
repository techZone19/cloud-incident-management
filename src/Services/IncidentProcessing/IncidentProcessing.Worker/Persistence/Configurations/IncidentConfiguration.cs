using IncidentProcessing.Worker.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IncidentProcessing.Worker.Persistence.Configurations;

public sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.HasKey(incident => incident.Id);
        builder.HasIndex(incident => incident.EventId).IsUnique();

        builder.Property(incident => incident.EventId)
            .IsRequired();
        builder.Property(incident => incident.Source)
            .IsRequired();
        builder.Property(incident => incident.Severity)
            .IsRequired();
        builder.Property(incident => incident.Message)
            .IsRequired();
        builder.Property(incident => incident.OccurredAtUtc)
            .HasColumnType("datetimeoffset");
    }
}
