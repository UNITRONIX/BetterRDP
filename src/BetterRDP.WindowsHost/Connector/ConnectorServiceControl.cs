using System.ServiceProcess;

namespace BetterRDP.WindowsHost.Connector;

public sealed record ConnectorServiceState(bool Installed, string State, bool Running);

public static class ConnectorServiceControl
{
    public const string ServiceName = "BetterRDP.Connector";

    public static ConnectorServiceState GetState()
    {
        try
        {
            using var controller = new ServiceController(ServiceName);
            var status = controller.Status;
            return new ConnectorServiceState(true, status.ToString(), status == ServiceControllerStatus.Running);
        }
        catch (InvalidOperationException)
        {
            return new ConnectorServiceState(false, "NotInstalled", false);
        }
        catch
        {
            return new ConnectorServiceState(false, "Unknown", false);
        }
    }

    public static bool Restart(TimeSpan? timeout = null)
    {
        var wait = timeout ?? TimeSpan.FromSeconds(20);
        using var controller = new ServiceController(ServiceName);
        if (controller.Status == ServiceControllerStatus.Running)
        {
            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, wait);
        }
        controller.Start();
        controller.WaitForStatus(ServiceControllerStatus.Running, wait);
        return true;
    }
}
