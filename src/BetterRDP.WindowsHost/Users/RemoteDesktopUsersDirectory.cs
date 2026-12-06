using System.Runtime.InteropServices;
using System.Security.Principal;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Users;

public sealed class RemoteDesktopUsersDirectory : IRdpUserDirectory
{
    private const string RemoteDesktopUsersSid = "S-1-5-32-555";
    private const int MemberAlreadyExists = 1378;
    private const int UserNotFound = 2221;

    public Task<string> GetGroupNameAsync(CancellationToken cancellationToken)
        => Task.Run(() => GroupName(), cancellationToken);

    public Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var group = GroupName();
            var status = NetApi.NetLocalGroupGetMembers(
                null,
                group,
                3,
                out var buffer,
                -1,
                out var read,
                out _,
                IntPtr.Zero);
            if (status != 0)
            {
                throw new HostOperationException($"Odczyt grupy „{group}” nie powiódł się (NetAPI {status}).");
            }

            try
            {
                var users = new List<RdpUser>(read);
                var stride = IntPtr.Size;
                for (var index = 0; index < read; index++)
                {
                    var namePointer = Marshal.ReadIntPtr(buffer, index * stride);
                    var name = Marshal.PtrToStringUni(namePointer);
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        users.Add(new RdpUser(name));
                    }
                }

                users.Sort((left, right) => string.Compare(left.AccountName, right.AccountName, StringComparison.CurrentCultureIgnoreCase));
                return (IReadOnlyList<RdpUser>)users;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    NetApi.NetApiBufferFree(buffer);
                }
            }
        }, cancellationToken);

    public Task AddMemberAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new HostOperationException("Podaj nazwę konta.");
            }

            var account = userName.Trim();
            if (!account.Contains('\\'))
            {
                account = $@"{Environment.MachineName}\{account}";
            }

            var info = new NetApi.LocalGroupMember { DomainAndName = account };
            var status = NetApi.NetLocalGroupAddMembers(null, GroupName(), 3, ref info, 1);
            if (status == MemberAlreadyExists)
            {
                throw new HostOperationException($"{account} jest już w grupie Pulpitu zdalnego.");
            }

            if (status == UserNotFound)
            {
                throw new HostOperationException($"Nie znaleziono konta {account}.");
            }

            if (status != 0)
            {
                throw new HostOperationException($"Dodanie {account} nie powiodło się (NetAPI {status}).");
            }
        }, cancellationToken);

    private static string GroupName()
    {
        var account = (NTAccount)new SecurityIdentifier(RemoteDesktopUsersSid).Translate(typeof(NTAccount));
        var value = account.Value;
        var slash = value.LastIndexOf('\\');
        return slash >= 0 ? value[(slash + 1)..] : value;
    }

    private static class NetApi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct LocalGroupMember
        {
            public string DomainAndName;
        }

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetLocalGroupGetMembers(
            string? serverName,
            string groupName,
            int level,
            out IntPtr buffer,
            int prefMaxLen,
            out int entriesRead,
            out int totalEntries,
            IntPtr resumeHandle);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetLocalGroupAddMembers(
            string? serverName,
            string groupName,
            int level,
            ref LocalGroupMember buffer,
            int totalEntries);

        [DllImport("Netapi32.dll")]
        internal static extern int NetApiBufferFree(IntPtr buffer);
    }
}
