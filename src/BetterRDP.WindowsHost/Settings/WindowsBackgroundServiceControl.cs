using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using BetterRDP.Core;

namespace BetterRDP.WindowsHost.Settings;

internal sealed class WindowsBackgroundServiceControl : IBackgroundServiceControl
{
    private const uint ScManagerAllAccess = 0xF003F;
    private const uint ServiceAllAccess = 0xF01FF;
    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceAutoStart = 2;
    private const uint ServiceDisabled = 4;
    private const uint ServiceErrorNormal = 1;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceConfigDescription = 1;
    private const int ErrorServiceDoesNotExist = 1060;

    public BackgroundServiceStart GetStart(string serviceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            return service.StartType == ServiceStartMode.Automatic
                ? BackgroundServiceStart.Automatic
                : BackgroundServiceStart.Other;
        }
        catch (InvalidOperationException exception) when (IsMissing(exception))
        {
            return BackgroundServiceStart.Missing;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            throw ServiceFailure(serviceName, exception);
        }
    }

    public void EnableAutomatic(string serviceName, string displayName, string description, string binaryPath)
    {
        var quotedPath = Quote(binaryPath);
        var manager = OpenScManager();
        try
        {
            var existing = OpenService(manager, serviceName, ServiceAllAccess);
            if (existing == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorServiceDoesNotExist)
                {
                    throw ServiceFailure(serviceName, new Win32Exception(error));
                }

                var created = CreateService(
                    manager,
                    serviceName,
                    displayName,
                    ServiceAllAccess,
                    ServiceWin32OwnProcess,
                    ServiceAutoStart,
                    ServiceErrorNormal,
                    quotedPath,
                    null,
                    IntPtr.Zero,
                    null,
                    "LocalSystem",
                    null);
                if (created == IntPtr.Zero)
                {
                    throw ServiceFailure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                }

                try
                {
                    TrySetDescription(created, serviceName, description);
                }
                finally
                {
                    CloseServiceHandle(created);
                }
            }
            else
            {
                try
                {
                    if (!ChangeServiceConfig(
                            existing,
                            ServiceNoChange,
                            ServiceAutoStart,
                            ServiceNoChange,
                            quotedPath,
                            null,
                            IntPtr.Zero,
                            null,
                            "LocalSystem",
                            null,
                            displayName))
                    {
                        throw ServiceFailure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                    }

                    TrySetDescription(existing, serviceName, description);
                }
                finally
                {
                    CloseServiceHandle(existing);
                }
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }

        RestartOrStart(serviceName);
    }

    public void DisableAndStop(string serviceName)
    {
        if (GetStart(serviceName) == BackgroundServiceStart.Missing)
        {
            return;
        }

        Stop(serviceName);
        SetStartType(serviceName, ServiceDisabled);
    }

    public void StopLeavingStartMode(string serviceName)
    {
        if (GetStart(serviceName) == BackgroundServiceStart.Missing)
        {
            return;
        }

        Stop(serviceName);
    }

    private static void RestartOrStart(string serviceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            service.Refresh();
            if (service.Status is ServiceControllerStatus.Running
                or ServiceControllerStatus.StartPending
                or ServiceControllerStatus.StopPending
                or ServiceControllerStatus.PausePending
                or ServiceControllerStatus.Paused
                or ServiceControllerStatus.ContinuePending)
            {
                if (service.Status != ServiceControllerStatus.StopPending)
                {
                    service.Stop();
                }

                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }

            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ServiceProcess.TimeoutException
                                           or Win32Exception)
        {
            throw ServiceFailure(serviceName, exception);
        }
    }

    private static void Stop(string serviceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            service.Refresh();
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                return;
            }

            if (service.Status != ServiceControllerStatus.StopPending)
            {
                service.Stop();
            }

            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ServiceProcess.TimeoutException
                                           or Win32Exception)
        {
            throw ServiceFailure(serviceName, exception);
        }
    }

    private static void SetStartType(string serviceName, uint startType)
    {
        var manager = OpenScManager();
        try
        {
            var service = OpenService(manager, serviceName, ServiceAllAccess);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceDoesNotExist)
                {
                    return;
                }

                throw ServiceFailure(serviceName, new Win32Exception(error));
            }

            try
            {
                if (!ChangeServiceConfig(
                        service,
                        ServiceNoChange,
                        startType,
                        ServiceNoChange,
                        null,
                        null,
                        IntPtr.Zero,
                        null,
                        null,
                        null,
                        null))
                {
                    throw ServiceFailure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                }
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    private static void TrySetDescription(IntPtr service, string serviceName, string description)
    {
        try
        {
            SetDescription(service, description);
        }
        catch (Win32Exception exception)
        {
            throw ServiceFailure(serviceName, exception);
        }
    }

    private static void SetDescription(IntPtr service, string description)
    {
        var info = new ServiceDescription { Description = description };
        if (!ChangeServiceConfig2(service, ServiceConfigDescription, ref info))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static IntPtr OpenScManager()
    {
        var manager = OpenSCManager(null, null, ScManagerAllAccess);
        if (manager == IntPtr.Zero)
        {
            throw ServiceFailure("SCManager", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        return manager;
    }

    private static string Quote(string path)
    {
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
        {
            return path;
        }

        return $"\"{path}\"";
    }

    private static bool IsMissing(InvalidOperationException exception)
        => exception.InnerException is Win32Exception win32 && win32.NativeErrorCode == ErrorServiceDoesNotExist;

    private static HostOperationException ServiceFailure(string serviceName, Exception exception)
    {
        var message = L.Format(
            "settings.startup.scm",
            ("name", serviceName),
            ("detail", exception.Message));
        if (!message.Contains(exception.Message, StringComparison.Ordinal))
        {
            message = $"{message} {serviceName}: {exception.Message}";
        }

        return new HostOperationException(message, exception);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ServiceDescription
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string Description;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateService(
        IntPtr manager,
        string serviceName,
        string displayName,
        uint desiredAccess,
        uint serviceType,
        uint startType,
        uint errorControl,
        string binaryPath,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? startName,
        string? password);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPath,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? startName,
        string? password,
        string? displayName);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref ServiceDescription info);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
