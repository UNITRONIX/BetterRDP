using BetterRDP.Connector;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Connector;
using BetterRDP.WindowsHost.Engine;
using BetterRDP.WindowsHost.Logging;
using BetterRDP.WindowsHost.Wts;

if (args.Length > 0 && string.Equals(args[0], "--pair", StringComparison.OrdinalIgnoreCase))
{
    return await PairCommand.RunAsync(args);
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = ConnectorBackgroundService.Name;
});
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<IAppLog>(new WindowsEventLogSink(FileAppLog.ForService()));
builder.Services.AddSingleton<ConnectorConfigStore>();
builder.Services.AddSingleton<ConnectorStatusStore>();
builder.Services.AddSingleton<BetterDeskPairingClient>();
builder.Services.AddSingleton<ISessionHostEngine, SessionHostEngine>();
builder.Services.AddSingleton<ISessionMonitor, WtsSessionMonitor>();
builder.Services.AddSingleton<ConnectorLoginThrottle>();
builder.Services.AddSingleton<IRdpBridge, IronRdpBridge>();
builder.Services.AddSingleton<DisconnectedSessionCleanup>();
builder.Services.AddHostedService<ConnectorWorker>();
builder.Services.AddHostedService<DisconnectedSessionCleanupWorker>();
builder.Build().Run();
return 0;

internal static class PairCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: BetterRDP.Connector --pair <server-url> <pairing-code> [device-name]");
            return 2;
        }

        var serverUrl = args[1];
        var code = args[2];
        var deviceName = args.Length > 3 ? string.Join(' ', args[3..]) : Environment.MachineName;
        var store = new ConnectorConfigStore();
        var statusStore = new ConnectorStatusStore(store);
        var existing = store.Load();

        HostIdentity identity;
        string deviceId;
        if (existing is not null && !string.IsNullOrWhiteSpace(existing.IdentityKeyPkcs8Base64))
        {
            identity = HostIdentity.ImportPkcs8(ConnectorIdentityProtection.UnprotectToPkcs8(existing));
            deviceId = existing.DeviceId;
        }
        else
        {
            identity = HostIdentity.Create();
            deviceId = ConnectorConfigStore.GenerateDeviceId();
        }

        using (identity)
        {
            var client = new BetterDeskPairingClient();
            BetterRdpPairResponse result;
            try
            {
                result = await client.PairAsync(serverUrl, code, deviceId, deviceName, identity, CancellationToken.None);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("Pairing request failed: " + exception.Message);
                return 1;
            }

            if (!result.Success)
            {
                Console.Error.WriteLine("Pairing rejected: " + (result.Error ?? "unknown error"));
                return 1;
            }

            var paired = ConnectorConfigStore.CreatePaired(
                serverUrl,
                result.DeviceId ?? deviceId,
                deviceName,
                identity,
                result.Fingerprint ?? identity.FingerprintHex);
            var config = existing is null
                ? paired
                : paired with
                {
                    Enabled = existing.Enabled,
                    MaxSessions = existing.MaxSessions,
                    AllowedAccounts = existing.AllowedAccounts
                };
            store.Save(config);
            statusStore.Write(new BetterDeskConnectorStatus(true, false, config.DeviceId, config.FingerprintHex));
            Console.WriteLine($"Paired {config.DeviceId}");
            Console.WriteLine($"Fingerprint: {config.FingerprintHex}");
            Console.WriteLine($"Config: {store.ConfigPath}");
            return 0;
        }
    }
}
