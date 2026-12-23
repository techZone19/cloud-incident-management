using IncidentProcessing.Worker.Configuration;

namespace IncidentProcessing.UnitTests;

public class RabbitMqSupervisorOptionsTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_WhenInitialDelayIsNotPositive_ThrowsArgumentOutOfRangeException(
        int initialDelaySeconds)
    {
        var options = new RabbitMqSupervisorOptions
        {
            InitialDelay = TimeSpan.FromSeconds(initialDelaySeconds)
        };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            options.Validate);

        Assert.Equal(nameof(options.InitialDelay), exception.ParamName);
    }

    [Fact]
    public void Validate_WhenMaxDelayIsLessThanInitialDelay_ThrowsArgumentOutOfRangeException()
    {
        var options = new RabbitMqSupervisorOptions
        {
            InitialDelay = TimeSpan.FromSeconds(2),
            MaxDelay = TimeSpan.FromSeconds(1)
        };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            options.Validate);

        Assert.Equal(nameof(options.MaxDelay), exception.ParamName);
    }

    [Fact]
    public void Validate_WhenMaxDelayExceedsThirtySeconds_ThrowsArgumentOutOfRangeException()
    {
        var options = new RabbitMqSupervisorOptions
        {
            InitialDelay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromSeconds(31)
        };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            options.Validate);

        Assert.Equal(nameof(options.MaxDelay), exception.ParamName);
    }
}
