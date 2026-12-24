using Microsoft.EntityFrameworkCore;

namespace IncidentQuery.Api.Data;

public sealed class IncidentReadDbContext(
    DbContextOptions<IncidentReadDbContext> options)
    : DbContext(options)
{
    public DbSet<IncidentReadModel> Incidents =>
        Set<IncidentReadModel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<IncidentReadModel>(entity =>
        {
            entity.ToTable("Incidents", "dbo");

            entity.HasKey(incident => incident.Id);

            entity.Property(incident => incident.EventId)
                .IsRequired();

            entity.Property(incident => incident.Source)
                .IsRequired();

            entity.Property(incident => incident.Severity)
                .IsRequired();

            entity.Property(incident => incident.Message)
                .IsRequired();

            entity.Property(incident => incident.OccurredAtUtc)
                .HasColumnType("datetimeoffset");
        });
    }
}
