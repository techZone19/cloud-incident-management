using IncidentProcessing.Worker.Persistence.Configurations;
using IncidentProcessing.Worker.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace IncidentProcessing.Worker.Persistence;

public sealed class IncidentDbContext(
    DbContextOptions<IncidentDbContext> options)
    : DbContext(options)
{
    public DbSet<Incident> Incidents => Set<Incident>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfiguration(new IncidentConfiguration());
    }
}
