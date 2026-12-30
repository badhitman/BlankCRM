////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

namespace RemoteCallLib;

/// <summary/>
public class TransactionLockModel(string lockName, object? lockKey, string? msg = null)
{
    /// <summary/>
    public string LockName { get; } = lockName;

    /// <summary/>
    public object? LockKey { get; } = lockKey;

    /// <summary/>
    public string? Message { get; } = msg;

    /// <summary/>
    public override string ToString()
    {
        return $"{LockName}.{LockKey}";
    }
}