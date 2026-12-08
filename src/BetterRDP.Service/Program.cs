using BetterRDP.Core.Services;
using BetterRDP.Service;
using BetterRDP.WindowsHost.Logging;
using BetterRDP.WindowsHost.Settings;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = BetterRdpBackgroundService.Name;
});
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<IAppLog, FileAppLog>();
builder.Services.AddHostedService<RdpKeepAliveWorker>();
builder.Build().Run();
