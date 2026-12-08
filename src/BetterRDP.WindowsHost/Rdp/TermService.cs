using System.ServiceProcess;
using BetterRDP.Core;

namespace BetterRDP.WindowsHost.Rdp;

internal static class TermService
{
    private const string ServiceName = "TermService";

    public static bool IsRunning()
    {
        try
        {
            using var service = new ServiceController(ServiceName);
            return service.Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static void EnsureRunning()
    {
        using var service = Open();
        service.Refresh();
        if (service.Status == ServiceControllerStatus.Running)
        {
            return;
        }

        try
        {
            if (service.Status is ServiceControllerStatus.StartPending)
            {
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(40));
                return;
            }

            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(40));
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ServiceProcess.TimeoutException or System.ComponentModel.Win32Exception)
        {
            throw new HostOperationException(
                L.Format("rdp.service.startfailed", ("name", ServiceName)),
                exception);
        }
    }

    /// <summary>
    /// Stops TermService and dependents so ServiceDll / engine files can be replaced on disk.
    /// Caller is responsible for starting the service again (e.g. via <see cref="Restart"/> or <see cref="EnsureRunning"/>).
    /// </summary>
    public static void StopForFileReplace()
    {
        using var service = Open();
        foreach (var dependent in service.DependentServices)
        {
            try
            {
                Stop(dependent);
            }
            finally
            {
                dependent.Dispose();
            }
        }

        Stop(service);
    }

    public static void Restart()
    {
        using var service = Open();
        var dependents = service.DependentServices
            .Where(dependent => dependent.Status is not ServiceControllerStatus.Stopped)
            .ToArray();

        foreach (var dependent in dependents)
        {
            Stop(dependent);
        }

        Stop(service);
        try
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ServiceProcess.TimeoutException
                                           or System.ComponentModel.Win32Exception)
        {
            throw new HostOperationException(
                L.Format("rdp.service.starttimeout", ("name", ServiceName)),
                exception);
        }

        foreach (var dependent in dependents)
        {
            try
            {
                dependent.Refresh();
                if (dependent.Status == ServiceControllerStatus.Running)
                {
                    continue;
                }

                dependent.Start();
                dependent.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ServiceProcess.TimeoutException)
            {
                throw new HostOperationException(
                    L.Format(
                        "rdp.service.dependentfailed",
                        ("name", ServiceName),
                        ("detail", dependent.ServiceName)),
                    exception);
            }
            finally
            {
                dependent.Dispose();
            }
        }
    }

    private static ServiceController Open()
    {
        try
        {
            return new ServiceController(ServiceName);
        }
        catch (InvalidOperationException exception)
        {
            throw new HostOperationException(L.Get("rdp.service.notfound"), exception);
        }
    }

    private static void Stop(ServiceController service)
    {
        if (service.Status == ServiceControllerStatus.Stopped)
        {
            return;
        }

        try
        {
            if (service.Status != ServiceControllerStatus.StopPending)
            {
                service.Stop();
            }

            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(40));
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ServiceProcess.TimeoutException or System.ComponentModel.Win32Exception)
        {
            throw new HostOperationException(
                L.Format("rdp.service.stopfailed", ("name", service.ServiceName)),
                exception);
        }
    }
}
