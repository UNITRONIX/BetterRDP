using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using BetterRDP.Core;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Settings;

public sealed class WindowsServiceManagement : IServiceManagement
{
    private const uint ScManagerAllAccess = 0xF003F;
    private const uint ServiceAllAccess = 0xF01FF;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceAutoStart = 2;
    private const uint ServiceManualStart = 3;
    private const uint ServiceDisabled = 4;
    private const uint ServiceConfigDelayedAutoStart = 2;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorInsufficientBuffer = 122;

    public ServiceStatus GetStatus(string serviceName)
    {
        try
        {
            using var controller = new ServiceController(serviceName);
            controller.Refresh();
            var state = MapState(controller.Status);
            var startKind = controller.StartType switch
            {
                ServiceStartMode.Automatic => IsDelayed(serviceName)
                    ? ServiceStartKind.AutomaticDelayed
                    : ServiceStartKind.Automatic,
                ServiceStartMode.Manual => ServiceStartKind.Manual,
                ServiceStartMode.Disabled => ServiceStartKind.Disabled,
                _ => ServiceStartKind.Automatic
            };
            return new ServiceStatus(serviceName, true, state, startKind);
        }
        catch (InvalidOperationException exception) when (IsMissing(exception))
        {
            return new ServiceStatus(serviceName, false, ServiceRunState.NotInstalled, ServiceStartKind.Missing);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            throw Failure(serviceName, exception);
        }
    }

    public void SetStartKind(string serviceName, ServiceStartKind kind)
    {
        var startType = kind switch
        {
            ServiceStartKind.Automatic or ServiceStartKind.AutomaticDelayed => ServiceAutoStart,
            ServiceStartKind.Manual => ServiceManualStart,
            ServiceStartKind.Disabled => ServiceDisabled,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported service start kind.")
        };

        var manager = OpenScManager();
        try
        {
            var service = OpenService(manager, serviceName, ServiceAllAccess);
            if (service == IntPtr.Zero)
            {
                throw Failure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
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
                    throw Failure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                }

                SetDelayed(service, serviceName, kind == ServiceStartKind.AutomaticDelayed);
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

    public void Start(string serviceName)
    {
        try
        {
            using var controller = new ServiceController(serviceName);
            controller.Refresh();
            if (controller.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
            {
                return;
            }

            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ServiceProcess.TimeoutException
                                           or Win32Exception)
        {
            throw Failure(serviceName, exception);
        }
    }

    public void Stop(string serviceName)
    {
        try
        {
            using var controller = new ServiceController(serviceName);
            controller.Refresh();
            if (controller.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
            {
                return;
            }

            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ServiceProcess.TimeoutException
                                           or Win32Exception)
        {
            throw Failure(serviceName, exception);
        }
    }

    public void Restart(string serviceName)
    {
        Stop(serviceName);
        Start(serviceName);
    }

    private static ServiceRunState MapState(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Stopped => ServiceRunState.Stopped,
        ServiceControllerStatus.StartPending => ServiceRunState.StartPending,
        ServiceControllerStatus.StopPending => ServiceRunState.StopPending,
        ServiceControllerStatus.Running => ServiceRunState.Running,
        ServiceControllerStatus.Paused or ServiceControllerStatus.PausePending or ServiceControllerStatus.ContinuePending
            => ServiceRunState.Paused,
        _ => ServiceRunState.Unknown
    };

    private static bool IsDelayed(string serviceName)
    {
        var manager = OpenScManager();
        try
        {
            var service = OpenService(manager, serviceName, ServiceQueryConfig);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceDoesNotExist)
                {
                    return false;
                }

                throw Failure(serviceName, new Win32Exception(error));
            }

            try
            {
                if (!QueryServiceConfig2(service, ServiceConfigDelayedAutoStart, IntPtr.Zero, 0, out var needed)
                    && Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                {
                    throw Failure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                }

                if (needed == 0)
                {
                    return false;
                }

                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!QueryServiceConfig2(service, ServiceConfigDelayedAutoStart, buffer, needed, out _))
                    {
                        throw Failure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
                    }

                    return Marshal.ReadInt32(buffer) != 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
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

    private static void SetDelayed(IntPtr service, string serviceName, bool delayed)
    {
        var info = new ServiceDelayedAutoStartInfo { DelayedAutostart = delayed ? 1 : 0 };
        if (!ChangeServiceConfig2(service, ServiceConfigDelayedAutoStart, ref info))
        {
            throw Failure(serviceName, new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    private static IntPtr OpenScManager()
    {
        var manager = OpenSCManager(null, null, ScManagerAllAccess);
        if (manager == IntPtr.Zero)
        {
            throw Failure("SCManager", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        return manager;
    }

    private static bool IsMissing(InvalidOperationException exception)
        => exception.InnerException is Win32Exception win32 && win32.NativeErrorCode == ErrorServiceDoesNotExist;

    private static HostOperationException Failure(string serviceName, Exception exception)
    {
        var message = L.Format(
            "services.error.scm",
            ("name", serviceName),
            ("detail", exception.Message));
        if (!message.Contains(exception.Message, StringComparison.Ordinal))
        {
            message = $"{message} {serviceName}: {exception.Message}";
        }

        return new HostOperationException(message, exception);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceDelayedAutoStartInfo
    {
        public int DelayedAutostart;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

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
    private static extern bool ChangeServiceConfig2(
        IntPtr service,
        uint infoLevel,
        ref ServiceDelayedAutoStartInfo info);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceConfig2(
        IntPtr service,
        uint infoLevel,
        IntPtr buffer,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
