namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Captured TermService / RDP host state before BetterRDP first points ServiceDll at the engine.
/// Used to restore stock Windows behavior on Disable / Uninstall.
/// </summary>
public sealed class WindowsHostStateSnapshot
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public DateTimeOffset CapturedUtc { get; set; }

    /// <summary>Raw ServiceDll registry value (may contain %SystemRoot%).</summary>
    public string ServiceDll { get; set; } = @"%SystemRoot%\System32\termsrv.dll";

    /// <summary>Registry value kind name: ExpandString or String.</summary>
    public string ServiceDllKind { get; set; } = "ExpandString";

    public static WindowsHostStateSnapshot CreateDefault()
        => new()
        {
            CapturedUtc = DateTimeOffset.UtcNow,
            ServiceDll = @"%SystemRoot%\System32\termsrv.dll",
            ServiceDllKind = "ExpandString"
        };
}
