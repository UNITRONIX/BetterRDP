namespace BetterRDP.Core;

public sealed class HostOperationException : Exception
{
    public HostOperationException(string message)
        : base(message)
    {
    }

    public HostOperationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
