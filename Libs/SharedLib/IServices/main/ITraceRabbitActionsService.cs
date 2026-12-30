////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

namespace SharedLib;

/// <summary>
/// ITraceRabbitActionsService RequiredQueues
/// </summary>
public interface ITraceRabbitActionsService
{
    /// <inheritdoc/>
    public Task<ResponseBaseModel> SaveActionAsync(TraceRabbitActionRequestModel req, CancellationToken token = default);
}
