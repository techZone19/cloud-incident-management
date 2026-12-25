
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.SqlServer.IntegrationTests.Infrastructure;
using IncidentProcessing.Worker.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.SqlClient;

namespace IncidentProcessing.SqlServer.IntegrationTests;

[Collection(SqlServerTestCollection.Name)]
public sealed class SqlIncidentProcessorTests
{
    private readonly SqlServerFixture _fixture;

    public SqlIncidentProcessorTests(SqlServerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ProcessAsync_ShouldPersistNewIncident()
    {
        var incidentEvent = CreateIncidentEvent();

        try
        {
            await ProcessAsync(incidentEvent);

            await using var dbContext = _fixture.CreateDbContext();

            var persistedIncident = await dbContext.Incidents
                .AsNoTracking()
                .SingleAsync(x => x.EventId == incidentEvent.EventId);

            Assert.NotEqual(Guid.Empty, persistedIncident.Id);
            Assert.Equal(incidentEvent.EventId, persistedIncident.EventId);
            Assert.Equal(incidentEvent.Source, persistedIncident.Source);
            Assert.Equal(incidentEvent.Severity, persistedIncident.Severity);
            Assert.Equal(incidentEvent.Message, persistedIncident.Message);
            Assert.Equal(
                incidentEvent.OccurredAtUtc,
                persistedIncident.OccurredAtUtc);
        }
        finally
        {
            await DeleteIncidentAsync(incidentEvent.EventId);
        }
    }

    [Fact]
    public async Task ProcessAsync_ShouldIgnoreSequentialDuplicate()
    {
        var incidentEvent = CreateIncidentEvent();

        try
        {
            await ProcessAsync(incidentEvent);
            await ProcessAsync(incidentEvent);

            await using var dbContext = _fixture.CreateDbContext();

            var matchingIncidents = await dbContext.Incidents
                .Where(x => x.EventId == incidentEvent.EventId)
                .ToListAsync();

            Assert.Single(matchingIncidents);
        }
        finally
        {
            await DeleteIncidentAsync(incidentEvent.EventId);
        }
    }

    [Fact]
    public async Task ProcessAsync_ShouldHandleConcurrentDuplicateDeliveries()
    {
        var incidentEvent = CreateIncidentEvent();

        try
        {
            var interceptor = new TwoPartySaveChangesInterceptor();

            var dbContextFactory =
                _fixture.CreateDbContextFactory(interceptor);

            var processorA = new SqlIncidentProcessor(
                dbContextFactory,
                NullLogger<SqlIncidentProcessor>.Instance);

            var processorB = new SqlIncidentProcessor(
                dbContextFactory,
                NullLogger<SqlIncidentProcessor>.Instance);

            await Task.WhenAll(
                processorA.ProcessAsync(
                    incidentEvent,
                    CancellationToken.None),
                processorB.ProcessAsync(
                    incidentEvent,
                    CancellationToken.None));

            await using var verificationContext =
                _fixture.CreateDbContext();

            var matchingCount = await verificationContext.Incidents
                .CountAsync(x => x.EventId == incidentEvent.EventId);

            Assert.Equal(1, matchingCount);
        }
        finally
        {
            await DeleteIncidentAsync(incidentEvent.EventId);
        }
    }

    [Fact]
    public async Task ProcessAsync_ShouldClassifyKnownPermanentDatabaseFailure()
    {
        var incidentEvent = new IncidentCreatedEvent(
            EventId: Guid.NewGuid(),
            Source: null!,
            Severity: "High",
            Message: "Testing database constraint violation.",
            OccurredAtUtc: DateTimeOffset.UtcNow);

        try
        {
            var processor = new SqlIncidentProcessor(
                _fixture.CreateDbContextFactory(),
                NullLogger<SqlIncidentProcessor>.Instance);

            var exception =
                await Assert.ThrowsAsync<PermanentIncidentProcessingException>(
                    () => processor.ProcessAsync(
                        incidentEvent,
                        CancellationToken.None));

            var dbUpdateException = Assert.IsType<DbUpdateException>(
                exception.InnerException);

            var sqlException = Assert.IsType<SqlException>(
                dbUpdateException.InnerException);

            Assert.Equal(515, sqlException.Number);
        }
        finally
        {
            await DeleteIncidentAsync(incidentEvent.EventId);
        }
    }

    [Fact]
    public async Task ProcessAsync_ShouldPropagateCancellation()
    {
        var incidentEvent = CreateIncidentEvent();

        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        var processor = new SqlIncidentProcessor(
            _fixture.CreateDbContextFactory(),
            NullLogger<SqlIncidentProcessor>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => processor.ProcessAsync(
                incidentEvent,
                cancellationTokenSource.Token));
    }

    private async Task ProcessAsync(IncidentCreatedEvent incidentEvent)
    {
        var processor = new SqlIncidentProcessor(
            _fixture.CreateDbContextFactory(),
            NullLogger<SqlIncidentProcessor>.Instance);

        await processor.ProcessAsync(
            incidentEvent,
            CancellationToken.None);
    }

    private async Task DeleteIncidentAsync(Guid eventId)
    {
        await using var dbContext = _fixture.CreateDbContext();

        var incident = await dbContext.Incidents
            .SingleOrDefaultAsync(x => x.EventId == eventId);

        if (incident is null)
        {
            return;
        }

        dbContext.Incidents.Remove(incident);
        await dbContext.SaveChangesAsync();
    }

    private static IncidentCreatedEvent CreateIncidentEvent()
    {
        return new IncidentCreatedEvent(
            EventId: Guid.NewGuid(),
            Source: "payment-service",
            Severity: "High",
            Message: "Payment processing failure during integration test.",
            OccurredAtUtc: DateTimeOffset.UtcNow);
    }
}
