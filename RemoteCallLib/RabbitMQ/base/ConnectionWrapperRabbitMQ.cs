////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using RabbitMQ.Client;
#if !DEBUG
using System.Text.Json.Serialization;
using System.Text.Json;
#endif

namespace RemoteCallLib;

/// <summary/>
public class ConnectionWrapperRabbitMQ(ConnectionFactory factoryConnection) : IDisposable
{
    IConnection _connection = default!;

    /// <summary/>
    public async Task<IConnection> GetSingletonConnection(CancellationToken stoppingToken = default)
    {
        _connection ??= await factoryConnection.CreateConnectionAsync(stoppingToken);
        return _connection;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _connection?.Dispose();
    }
}