
using IncidentQuery.Api.Data;
using IncidentQuery.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace IncidentQuery.UnitTests;

public sealed class IncidentQueryServiceTests
{
    [Fact]
    public async Task GetIncidentsAsync_ShouldReturnIncidentsInDescendingOrderWithPagination()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow;

        var older = CreateIncident(
            Guid.NewGuid(), "Low", now.AddHours(-3));

        var middle = CreateIncident(
            Guid.NewGuid(), "Medium", now.AddHours(-2));

        var newest = CreateIncident(
            Guid.NewGuid(), "High", now.AddHours(-1));

        dbContext.Incidents.AddRange(older, middle, newest);
        await dbContext.SaveChangesAsync();

        var service = new IncidentQueryService(dbContext);

        var firstPage = await service.GetIncidentsAsync(
            page: 1,
            pageSize: 2,
            severity: null,
            CancellationToken.None);

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(2, firstPage.TotalPages);
        Assert.Equal(1, firstPage.Page);
        Assert.Equal(2, firstPage.PageSize);

        Assert.Equal(
            new[] { newest.EventId, middle.EventId },
            firstPage.Items.Select(item => item.EventId));

        var secondPage = await service.GetIncidentsAsync(
            page: 2,
            pageSize: 2,
            severity: null,
            CancellationToken.None);

        Assert.Single(secondPage.Items);
        Assert.Equal(older.EventId, secondPage.Items[0].EventId);
    }

    [Fact]
    public async Task GetIncidentsAsync_ShouldFilterBySeverity()
    {
        await using var dbContext = CreateDbContext();

        dbContext.Incidents.AddRange(
            CreateIncident(Guid.NewGuid(), "High", DateTimeOffset.UtcNow),
            CreateIncident(Guid.NewGuid(), "Low", DateTimeOffset.UtcNow),
            CreateIncident(Guid.NewGuid(), "High", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var service = new IncidentQueryService(dbContext);

        var result = await service.GetIncidentsAsync(
            page: 1,
            pageSize: 10,
            severity: " High ",
            CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.All(
            result.Items,
            item => Assert.Equal("High", item.Severity));
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnMatchingIncident()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        var incident = CreateIncident(
            eventId,
            "Critical",
            DateTimeOffset.UtcNow);

        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync();

        var service = new IncidentQueryService(dbContext);

        var result = await service.GetIncidentByEventIdAsync(
            eventId,
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal("Critical", result.Severity);
        Assert.Equal(incident.Source, result.Source);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnNullWhenIncidentDoesNotExist()
    {
        await using var dbContext = CreateDbContext();

        var service = new IncidentQueryService(dbContext);

        var result = await service.GetIncidentByEventIdAsync(
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Null(result);
    }

    private static IncidentReadDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<IncidentReadDbContext>()
            .UseInMemoryDatabase($"IncidentQueryTests-{Guid.NewGuid():N}")
            .Options;

        return new IncidentReadDbContext(options);
    }

    private static IncidentReadModel CreateIncident(
        Guid eventId,
        string severity,
        DateTimeOffset occurredAtUtc)
    {
        return new IncidentReadModel
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Source = "payment-service",
            Severity = severity,
            Message = $"Test incident - {severity}",
            OccurredAtUtc = occurredAtUtc
        };
    }
}
