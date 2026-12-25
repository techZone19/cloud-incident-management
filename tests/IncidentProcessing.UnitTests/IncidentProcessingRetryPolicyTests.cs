using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Processing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IncidentProcessing.UnitTests;

public class IncidentProcessingRetryPolicyTests
{
    [Fact]
    public async Task ExecuteAsync_WhenFirstAttemptSucceeds_DoesNotRetry()
    {
        var policy = CreatePolicy(maxAttempts: 3);
        var attempts = 0;

        await policy.ExecuteAsync(
            _ =>
            {
                attempts++;
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task ExecuteAsync_AfterTransientFailures_RetriesUntilSuccess()
    {
        var policy = CreatePolicy(maxAttempts: 4);
        var attempts = 0;

        await policy.ExecuteAsync(
            _ =>
            {
                attempts++;

                if (attempts < 3)
                {
                    throw new TransientIncidentProcessingException(
                        "Temporary processing failure.");
                }

                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task ExecuteAsync_WhenAttemptsAreExhausted_PropagatesFinalTransientException()
    {
        var policy = CreatePolicy(maxAttempts: 3);
        var attempts = 0;
        var finalException = new TransientIncidentProcessingException(
            "Final transient processing failure.");

        var actualException =
            await Assert.ThrowsAsync<TransientIncidentProcessingException>(
                () => policy.ExecuteAsync(
                    _ =>
                    {
                        attempts++;
                        throw attempts == 3
                            ? finalException
                            : new TransientIncidentProcessingException(
                                "Temporary processing failure.");
                    },
                    CancellationToken.None));

        Assert.Same(finalException, actualException);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOperationThrowsNonTransientException_DoesNotRetry()
    {
        var policy = CreatePolicy(maxAttempts: 3);
        var attempts = 0;
        var expectedException = new InvalidOperationException(
            "Non-transient processing failure.");

        var actualException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => policy.ExecuteAsync(
                _ =>
                {
                    attempts++;
                    throw expectedException;
                },
                CancellationToken.None));

        Assert.Same(expectedException, actualException);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCancelledDuringBackoff_PropagatesCancellationWithoutRetry()
    {
        using var cancellationSource = new CancellationTokenSource();
        var policy = CreatePolicy(maxAttempts: 3);
        var attempts = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => policy.ExecuteAsync(
                _ =>
                {
                    attempts++;
                    cancellationSource.Cancel();
                    throw new TransientIncidentProcessingException(
                        "Temporary processing failure.");
                },
                cancellationSource.Token));

        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, -1, 0)]
    [InlineData(3, 0, -1)]
    [InlineData(3, 2, 1)]
    public void Constructor_WithInvalidRetryOptions_ThrowsArgumentOutOfRangeException(
        int maxAttempts,
        int initialDelaySeconds,
        int maxDelaySeconds)
    {
        var options = new ProcessingRetryOptions
        {
            MaxAttempts = maxAttempts,
            InitialDelay = TimeSpan.FromSeconds(initialDelaySeconds),
            MaxDelay = TimeSpan.FromSeconds(maxDelaySeconds)
        };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => CreatePolicy(options));
    }

    private static IncidentProcessingRetryPolicy CreatePolicy(int maxAttempts)
    {
        return CreatePolicy(new ProcessingRetryOptions
        {
            MaxAttempts = maxAttempts,
            InitialDelay = TimeSpan.Zero,
            MaxDelay = TimeSpan.Zero
        });
    }

    private static IncidentProcessingRetryPolicy CreatePolicy(
        ProcessingRetryOptions options)
    {
        return new IncidentProcessingRetryPolicy(
            Options.Create(options),
            NullLogger<IncidentProcessingRetryPolicy>.Instance);
    }
}
