
using System.Collections.Concurrent;
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Processing;

namespace Messaging.Transport.IntegrationTests.Fakes;

internal sealed class RecordingIncidentProcessor : IIncidentProcessor
{
    private readonly ConcurrentDictionary<Guid, ProcessingProbe> _probes = new();

    public ProcessingProbe Expect(
        Guid eventId,
        int transientFailures = 0)
    {
        if (transientFailures < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(transientFailures));
        }

        var probe = new ProcessingProbe(transientFailures);

        if (!_probes.TryAdd(eventId, probe))
        {
            throw new InvalidOperationException(
                $"A probe already exists for event {eventId}.");
        }

        return probe;
    }

    public Task ProcessAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken)
    {
        if (!_probes.TryGetValue(incidentEvent.EventId, out var probe))
        {
            throw new InvalidOperationException(
                $"No processing probe registered for event {incidentEvent.EventId}.");
        }

        return probe.ProcessAsync(incidentEvent, cancellationToken);
    }
}

internal sealed class ProcessingProbe
{
    private int _remainingTransientFailures;
    private int _attemptCount;

    public ProcessingProbe(int transientFailures)
    {
        _remainingTransientFailures = transientFailures;
    }

    public TaskCompletionSource<IncidentCreatedEvent> Processed { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int AttemptCount => Volatile.Read(ref _attemptCount);

    public Task ProcessAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Interlocked.Increment(ref _attemptCount);

        if (TryConsumeTransientFailure())
        {
            throw new TransientIncidentProcessingException(
                "Simulated transient processing failure.");
        }

        Processed.TrySetResult(incidentEvent);

        return Task.CompletedTask;
    }

    private bool TryConsumeTransientFailure()
    {
        while (true)
        {
            var remaining = Volatile.Read(ref _remainingTransientFailures);

            if (remaining <= 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(
                    ref _remainingTransientFailures,
                    remaining - 1,
                    remaining) == remaining)
            {
                return true;
            }
        }
    }
}
