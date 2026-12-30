////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

namespace RemoteCallLib;

/// <inheritdoc/>
public class TransactionLockModel(string lockName, object? lockKey, string? msg = null)
{
    /// <inheritdoc/>
    public string LockName { get; } = lockName;

    /// <inheritdoc/>
    public object? LockKey { get; } = lockKey;

    /// <inheritdoc/>
    public string? Message { get; } = msg;

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"{LockName}.{LockKey}";
    }
}