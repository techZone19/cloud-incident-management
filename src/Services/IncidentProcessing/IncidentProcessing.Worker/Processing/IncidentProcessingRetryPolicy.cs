using IncidentProcessing.Worker.Configuration;
using Microsoft.Extensions.Options;

namespace IncidentProcessing.Worker.Processing;

public sealed class IncidentProcessingRetryPolicy
{
    private readonly ProcessingRetryOptions _options;
    private readonly ILogger<IncidentProcessingRetryPolicy> _logger;

    public IncidentProcessingRetryPolicy(
        IOptions<ProcessingRetryOptions> options,
        ILogger<IncidentProcessingRetryPolicy> logger)
    {
        _options = options.Value;
        _options.Validate();
        _logger = logger;
    }

    public async Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var attempt = 0;

        while (attempt < _options.MaxAttempts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            attempt++;

            try
            {
                await operation(cancellationToken);
                return;
            }
            catch (TransientIncidentProcessingException)
                when (attempt < _options.MaxAttempts)
            {
                var delay = GetDelayAfterAttempt(attempt);

                _logger.LogWarning(
                    "Transient incident processing failure. Retrying attempt {RetryAttempt} of {MaxAttempts} after {RetryDelay}.",
                    attempt + 1,
                    _options.MaxAttempts,
                    delay);

                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private TimeSpan GetDelayAfterAttempt(int failedAttempt)
    {
        var delay = _options.InitialDelay;

        for (var attempt = 1;
             attempt < failedAttempt && delay < _options.MaxDelay;
             attempt++)
        {
            var remainingBeforeCap = _options.MaxDelay - delay;
            delay = delay > remainingBeforeCap
                ? _options.MaxDelay
                : delay + delay;
        }

        return delay;
    }
}
