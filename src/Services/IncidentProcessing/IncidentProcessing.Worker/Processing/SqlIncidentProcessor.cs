using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Persistence;
using IncidentProcessing.Worker.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IncidentProcessing.Worker.Processing;

public sealed partial class SqlIncidentProcessor : IIncidentProcessor
{
    private const string EventIdIndexName = "IX_Incidents_EventId";

    private readonly IDbContextFactory<IncidentDbContext> _dbContextFactory;
    private readonly ILogger<SqlIncidentProcessor> _logger;

    public SqlIncidentProcessor(
        IDbContextFactory<IncidentDbContext> dbContextFactory,
        ILogger<SqlIncidentProcessor> logger)
    {
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    [LoggerMessage(
   EventId = 1,
   Level = LogLevel.Information,
   Message = "Incident event {EventId} was already processed.")]
    private static partial void LogIncidentAlreadyProcessed(
   ILogger logger,
   Guid eventId);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Incident event {EventId} was concurrently processed by another delivery.")]
    private static partial void LogIncidentConcurrentlyProcessed(
        ILogger logger,
        Guid eventId);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "Processed incident event {EventId}.")]
    private static partial void LogIncidentProcessed(
        ILogger logger,
        Guid eventId);


    public async Task ProcessAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken)
    {
        await using var dbContext =
            await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        try
        {
            if (await dbContext.Incidents.AnyAsync(
                    incident => incident.EventId == incidentEvent.EventId,
                    cancellationToken))
            {
                LogIncidentAlreadyProcessed(_logger, incidentEvent.EventId);
                return;
            }

            var incident = new Incident
            {
                EventId = incidentEvent.EventId,
                Source = incidentEvent.Source,
                Severity = incidentEvent.Severity,
                Message = incidentEvent.Message,
                OccurredAtUtc = incidentEvent.OccurredAtUtc
            };

            dbContext.Incidents.Add(incident);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (IsDuplicateEventIdViolation(exception))
        {
            LogIncidentConcurrentlyProcessed(_logger, incidentEvent.EventId);
            return;
        }
        catch (Exception exception)
            when (ContainsKnownPermanentSqlException(exception))
        {
            _logger.LogError(
                exception,
                "Permanent SQL Server data-integrity failure while processing incident event {EventId}.",
                incidentEvent.EventId);

            throw new PermanentIncidentProcessingException(
                "A permanent SQL Server data-integrity failure occurred while processing the incident.",
                exception);
        }
        catch (Exception exception)
            when (ContainsTransientSqlException(exception))
        {
            _logger.LogWarning(
                exception,
                "Transient SQL Server failure while processing incident event {EventId}.",
                incidentEvent.EventId);

            throw new TransientIncidentProcessingException(
                "A transient SQL Server failure occurred while processing the incident.",
                exception);
        }

        LogIncidentProcessed(_logger, incidentEvent.EventId);
    }

    private static bool IsDuplicateEventIdViolation(
        DbUpdateException exception)
    {
        for (Exception? current = exception;
             current is not null;
             current = current.InnerException)
        {
            if (current is not SqlException sqlException)
            {
                continue;
            }

            foreach (SqlError error in sqlException.Errors)
            {
                if ((error.Number is 2601 or 2627) &&
                    error.Message.Contains(
                        EventIdIndexName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsKnownPermanentSqlException(Exception exception)
    {
        for (Exception? current = exception;
             current is not null;
             current = current.InnerException)
        {
            if (current is not SqlException sqlException)
            {
                continue;
            }

            foreach (SqlError error in sqlException.Errors)
            {
                if (error.Number == 515)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsTransientSqlException(Exception exception)
    {
        for (Exception? current = exception;
             current is not null;
             current = current.InnerException)
        {
            if (current is SqlException sqlException &&
                sqlException.IsTransient)
            {
                return true;
            }
        }

        return false;
    }
}
