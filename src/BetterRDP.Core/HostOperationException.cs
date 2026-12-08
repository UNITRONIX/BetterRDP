namespace BetterRDP.Core;

public sealed class HostOperationException : Exception
{
    public HostOperationException(string message, string? code = null)
        : base(message)
    {
        Code = code;
    }

    public HostOperationException(string message, Exception innerException, string? code = null)
        : base(message, innerException)
    {
        Code = code;
    }

    public string? Code { get; }
}
