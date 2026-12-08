namespace BetterRDP.WindowsHost.Rdp;

/// <summary>
/// Keeps the Windows Remote Desktop listener running. The background service calls this
/// before anyone logs on. It does not install or relink the session engine.
/// </summary>
public static class RdpListenerKeepAlive
{
    public static void EnsureRunning() => TermService.EnsureRunning();
}
