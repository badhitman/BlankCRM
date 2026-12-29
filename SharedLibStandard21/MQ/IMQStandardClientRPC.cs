////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RemoteCallLib;

/// <summary>
/// Удалённый вызов команд (MQ client)
/// </summary>
public interface IMQStandardClientRPC
{
    /// <summary>
    /// Удалённый вызов метода через MQ
    /// </summary>
    public Task<T?> MqRemoteCallAsync<T>(string queue, object? request = null, IDictionary<string, object?>? headers = null, bool waitResponse = true, CancellationToken token = default);
}