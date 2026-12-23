using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Parsing;

namespace IncidentProcessing.UnitTests;

public class IncidentEventParserTests
{
    private const string DeserializationFailureReason =
        "The message is not valid incident event JSON.";

    private static readonly JsonSerializerOptions SerializerOptions =
        JsonSerializerOptions.Web;

    [Fact]
    public void TryParse_WithValidJson_ReturnsIncidentEvent()
    {
        var expected = CreateValidEvent();
        var payload = Serialize(expected);

        var parsed = IncidentEventParser.TryParse(
            payload,
            out var incidentEvent,
            out var failureReason);

        Assert.True(parsed);
        Assert.Equal(expected, incidentEvent);
        Assert.Null(failureReason);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{not-json}")]
    public void TryParse_WithMalformedJson_ReturnsFailure(string json)
    {
        var parsed = IncidentEventParser.TryParse(
            Encoding.UTF8.GetBytes(json),
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.Equal(DeserializationFailureReason, failureReason);
    }

    [Fact]
    public void TryParse_WithNullJson_ReturnsFailure()
    {
        var parsed = IncidentEventParser.TryParse(
            Encoding.UTF8.GetBytes("null"),
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.Equal(
            "The JSON payload does not contain an incident event.",
            failureReason);
    }

    [Theory]
    [InlineData("eventId")]
    [InlineData("source")]
    [InlineData("severity")]
    [InlineData("message")]
    public void TryParse_WithMissingRequiredProperty_ReturnsFailure(string propertyName)
    {
        var payload = SerializeWithoutProperty(propertyName);

        var parsed = IncidentEventParser.TryParse(
            payload,
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.Equal(DeserializationFailureReason, failureReason);
    }

    [Fact]
    public void TryParse_WithMissingTimestamp_ReturnsFailure()
    {
        var payload = SerializeWithoutProperty("occurredAtUtc");

        var parsed = IncidentEventParser.TryParse(
            payload,
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.Equal(DeserializationFailureReason, failureReason);
    }

    [Fact]
    public void TryParse_WithEmptyEventId_ReturnsFailure()
    {
        var incident = CreateValidEvent() with { EventId = Guid.Empty };

        var parsed = IncidentEventParser.TryParse(
            Serialize(incident),
            out var parsedEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(parsedEvent);
        Assert.False(string.IsNullOrWhiteSpace(failureReason));
    }

    [Fact]
    public void TryParse_WithDefaultTimestamp_ReturnsFailure()
    {
        var incident = CreateValidEvent() with
        {
            OccurredAtUtc = default
        };

        var parsed = IncidentEventParser.TryParse(
            Serialize(incident),
            out var parsedEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(parsedEvent);
        Assert.Contains("timestamp", failureReason);
    }

    [Theory]
    [InlineData("source", "")]
    [InlineData("source", "  ")]
    [InlineData("severity", "")]
    [InlineData("severity", "  ")]
    [InlineData("message", "")]
    [InlineData("message", "  ")]
    public void TryParse_WithInvalidRequiredText_ReturnsFailure(
        string propertyName,
        string value)
    {
        var payload = SerializeWithTextProperty(propertyName, value);

        var parsed = IncidentEventParser.TryParse(
            payload,
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.False(string.IsNullOrWhiteSpace(failureReason));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("severity")]
    [InlineData("message")]
    public void TryParse_WithExplicitNullInNonNullableProperty_ReturnsDeserializationFailure(
        string propertyName)
    {
        var payload = SerializeWithTextProperty(propertyName, null);

        var parsed = IncidentEventParser.TryParse(
            payload,
            out var incidentEvent,
            out var failureReason);

        Assert.False(parsed);
        Assert.Null(incidentEvent);
        Assert.Equal(DeserializationFailureReason, failureReason);
    }

    private static IncidentCreatedEvent CreateValidEvent()
    {
        return new IncidentCreatedEvent(
            Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);
    }

    private static byte[] Serialize(IncidentCreatedEvent incidentEvent)
    {
        return JsonSerializer.SerializeToUtf8Bytes(incidentEvent, SerializerOptions);
    }

    private static byte[] SerializeWithoutProperty(string propertyName)
    {
        var json = JsonNode.Parse(Serialize(CreateValidEvent()))!.AsObject();
        json.Remove(propertyName);
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }

    private static byte[] SerializeWithTextProperty(
        string propertyName,
        string? value)
    {
        var json = JsonNode.Parse(Serialize(CreateValidEvent()))!.AsObject();
        json[propertyName] = value;
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }
}
