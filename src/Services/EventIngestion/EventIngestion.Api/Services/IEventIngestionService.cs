using System;

namespace EventIngestion.Api.Services;

public interface IEventIngestionService
{
    Task<Guid> ReceiveEventAsync(
          string source,
          string severity,
          string message,
          CancellationToken cancellationToken = default);

}
