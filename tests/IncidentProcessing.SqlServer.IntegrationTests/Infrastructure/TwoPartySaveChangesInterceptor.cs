using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace IncidentProcessing.SqlServer.IntegrationTests.Infrastructure;

public sealed class TwoPartySaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly TaskCompletionSource<bool> _bothArrived =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _arrivalCount;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _arrivalCount) == 2)
        {
            _bothArrived.TrySetResult(true);
        }

        // Wait until both DbContext instances reach SaveChangesAsync.
        // Timeout prevents a hanging test if one operation never arrives.
        await _bothArrived.Task.WaitAsync(
            TimeSpan.FromSeconds(15),
            cancellationToken);

        return result;
    }
}
