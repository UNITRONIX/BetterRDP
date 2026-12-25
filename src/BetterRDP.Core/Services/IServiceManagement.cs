namespace BetterRDP.Core.Services;

public enum ServiceStartKind
{
    Missing,
    Automatic,
    AutomaticDelayed,
    Manual,
    Disabled
}

public enum ServiceRunState
{
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    Paused,
    Unknown
}

public sealed record ServiceStatus(
    string Name,
    bool Installed,
    ServiceRunState State,
    ServiceStartKind StartKind)
{
    public bool IsRunning => State == ServiceRunState.Running;

    public bool CanStart => Installed
        && State is ServiceRunState.Stopped or ServiceRunState.Paused;

    public bool CanStop => Installed
        && State is ServiceRunState.Running or ServiceRunState.Paused;
}

public interface IServiceManagement
{
    ServiceStatus GetStatus(string serviceName);

    void SetStartKind(string serviceName, ServiceStartKind kind);

    void Start(string serviceName);

    void Stop(string serviceName);

    void Restart(string serviceName);
}
