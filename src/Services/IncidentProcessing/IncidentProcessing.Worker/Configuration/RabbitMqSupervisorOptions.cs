namespace IncidentProcessing.Worker.Configuration;

public sealed class RabbitMqSupervisorOptions
{
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    public void Validate()
    {
        if (InitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(InitialDelay),
                "The RabbitMQ supervisor initial delay must be positive.");
        }

        if (MaxDelay < InitialDelay ||
            MaxDelay > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxDelay),
                "The RabbitMQ supervisor maximum delay must be at least the initial delay and no more than 30 seconds.");
        }
    }
}
