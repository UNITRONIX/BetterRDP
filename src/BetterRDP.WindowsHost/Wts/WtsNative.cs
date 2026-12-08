using System.Runtime.InteropServices;

namespace BetterRDP.WindowsHost.Wts;

internal static class WtsNative
{
    internal static readonly IntPtr CurrentServer = IntPtr.Zero;

    internal const int SessionInfoVersion = 1;

    internal enum InfoClass
    {
        UserName = 5,
        DomainName = 7,
        ClientName = 10,
        ClientAddress = 14,
        ClientProtocolType = 16,
        SessionInfo = 24
    }

    internal const int ClientNameLength = 20;
    internal const int DomainLength = 17;
    internal const int UserNameLength = 20;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SessionInfo
    {
        public int SessionId;
        public IntPtr WinStationName;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WtsInfo
    {
        public int State;
        public int SessionId;
        public int IncomingBytes;
        public int OutgoingBytes;
        public int IncomingFrames;
        public int OutgoingFrames;
        // WTSINFOW uses CLIENTNAME_LENGTH+1 / DOMAIN_LENGTH+1 / USERNAME_LENGTH+1.
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ClientNameLength + 1)]
        public string ClientName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DomainLength + 1)]
        public string Domain;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = UserNameLength + 1)]
        public string UserName;
        public long ConnectTime;
        public long DisconnectTime;
        public long LastInputTime;
        public long LogonTime;
        public long CurrentTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ClientAddress
    {
        public uint AddressFamily;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)]
        public byte[]? Address;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool WTSEnumerateSessions(
        IntPtr hServer,
        int reserved,
        int version,
        out IntPtr sessionInfo,
        out int count);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool WTSQuerySessionInformation(
        IntPtr hServer,
        int sessionId,
        InfoClass infoClass,
        out IntPtr buffer,
        out int bytesReturned);

    [DllImport("wtsapi32.dll")]
    internal static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    internal static extern bool WTSDisconnectSession(IntPtr hServer, int sessionId, bool wait);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    internal static extern bool WTSLogoffSession(IntPtr hServer, int sessionId, bool wait);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool WTSSendMessage(
        IntPtr hServer,
        int sessionId,
        string title,
        int titleLength,
        string message,
        int messageLength,
        int style,
        int timeout,
        out int response,
        bool wait);

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentProcessId();

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);
}
