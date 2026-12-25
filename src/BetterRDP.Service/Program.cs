using BetterRDP.Core.Services;
using BetterRDP.Service;
using BetterRDP.WindowsHost.Logging;
using BetterRDP.WindowsHost.Settings;
using BetterRDP.WindowsHost.Wts;
using Microsoft.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = BetterRdpBackgroundService.Name;
});
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(15);
});
// Warnings and errors also reach the Application event log: a headless service that cannot write
// ProgramData has no other way to tell anybody that nothing is being enforced.
builder.Services.AddSingleton<IAppLog>(new WindowsEventLogSink(FileAppLog.ForService()));
builder.Services.AddSingleton<ISessionMonitor, WtsSessionMonitor>();
builder.Services.AddSingleton<IHostPolicyStore>(sp => new MachinePolicyStore(sp.GetRequiredService<IAppLog>()));
builder.Services.AddHostedService<RdpKeepAliveWorker>();
builder.Services.AddHostedService<SessionPolicyWorker>();
builder.Build().Run();
