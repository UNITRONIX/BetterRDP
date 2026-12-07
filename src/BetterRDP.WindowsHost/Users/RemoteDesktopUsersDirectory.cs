using System.Runtime.InteropServices;
using System.Security.Principal;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Users;

public sealed class RemoteDesktopUsersDirectory : IRdpUserDirectory
{
    private const string RemoteDesktopUsersSid = "S-1-5-32-555";

    // NetAPI / Win32 results we translate to readable host messages.
    private const int AccessDenied = 5;
    private const int MemberAlreadyExists = 1378;
    private const int MemberNotInGroup = 1377;
    private const int UserNameNotFound = 2221;
    private const int UserAlreadyExists = 2224;
    private const int PasswordTooShort = 2245;
    private const int PasswordRestriction = 1325;
    private const int PasswordRejected = 2247;

    // usri*_flags bits from lmaccess.h.
    private const int UfAccountDisable = 0x0002;
    private const int UfLockout = 0x0010;
    private const int UfDontExpirePassword = 0x10000;
    private const int UfPasswordExpired = 0x00800000;

    public Task<string> GetGroupNameAsync(CancellationToken cancellationToken)
        => Task.Run(() => GroupName(), cancellationToken);

    public Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var users = ReadMemberNames()
                .Select(name => Describe(name, cancellationToken))
                .ToList();

            users.Sort((left, right) => string.Compare(left.AccountName, right.AccountName, StringComparison.CurrentCultureIgnoreCase));
            return (IReadOnlyList<RdpUser>)users;
        }, cancellationToken);

    public Task AddMemberAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var account = Qualified(userName);

            var info = new NetApi.LocalGroupMember { DomainAndName = account };
            var status = NetApi.NetLocalGroupAddMembers(null, GroupName(), 3, ref info, 1);
            switch (status)
            {
                case 0:
                    return;
                case MemberAlreadyExists:
                    throw new HostOperationException($"{account} jest już w grupie {GroupName()}.");
                case UserNameNotFound:
                    throw new HostOperationException($"Nie znaleziono konta {account}. Utwórz je najpierw w systemie.");
                case AccessDenied:
                    throw new HostOperationException("Brak uprawnień do zmiany grupy. Uruchom BetterRDP jako administrator.");
                default:
                    throw new HostOperationException($"Dodanie {account} nie powiodło się (NetAPI {status}).");
            }
        }, cancellationToken);

    public Task RemoveMemberAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var account = Qualified(userName);

            var info = new NetApi.LocalGroupMember { DomainAndName = account };
            var status = NetApi.NetLocalGroupDelMembers(null, GroupName(), 3, ref info, 1);
            switch (status)
            {
                case 0:
                    return;
                case MemberNotInGroup:
                    throw new HostOperationException($"{account} nie jest w grupie {GroupName()}.");
                case UserNameNotFound:
                    throw new HostOperationException($"Nie znaleziono konta {account}.");
                case AccessDenied:
                    throw new HostOperationException("Brak uprawnień do zmiany grupy. Uruchom BetterRDP jako administrator.");
                default:
                    throw new HostOperationException($"Usunięcie {account} z grupy nie powiodło się (NetAPI {status}).");
            }
        }, cancellationToken);

    public Task<RdpAccountLookup> LookupAccountAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domain, leaf) = Split(userName);
            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException("Podaj nazwę konta.");
            }

            var isForeignDomain = domain.Length > 0 && !IsMachineName(domain);
            if (!isForeignDomain && ReadLocalFlags(leaf) is null)
            {
                return RdpAccountLookup.NotFound;
            }

            return IsGroupMember(leaf)
                ? RdpAccountLookup.Member
                : RdpAccountLookup.NotMember;
        }, cancellationToken);

    public Task CreateLocalUserAndGrantRdpAsync(string userName, string password, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, leaf) = Split(userName);
            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException("Podaj nazwę konta.");
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new HostOperationException("Podaj hasło dla nowego konta.");
            }

            if (ReadLocalFlags(leaf) is not null)
            {
                throw new HostOperationException($"Konto {leaf} już istnieje na tym komputerze.");
            }

            var info = new NetApi.UserInfo1
            {
                Name = leaf,
                Password = password,
                Privilege = NetApi.UserPrivUser,
                Flags = NetApi.UfScript
            };

            var status = NetApi.NetUserAdd(null, 1, ref info, out _);
            switch (status)
            {
                case 0:
                    break;
                case UserAlreadyExists:
                    throw new HostOperationException($"Konto {leaf} już istnieje na tym komputerze.");
                case PasswordTooShort:
                case PasswordRejected:
                case PasswordRestriction:
                    throw new HostOperationException("Hasło nie spełnia wymagań polityki haseł tego komputera.");
                case AccessDenied:
                    throw new HostOperationException("Brak uprawnień do utworzenia konta. Uruchom BetterRDP jako administrator.");
                default:
                    throw new HostOperationException($"Utworzenie konta {leaf} nie powiodło się (NetAPI {status}).");
            }

            try
            {
                var member = new NetApi.LocalGroupMember { DomainAndName = $@"{Environment.MachineName}\{leaf}" };
                var addStatus = NetApi.NetLocalGroupAddMembers(null, GroupName(), 3, ref member, 1);
                if (addStatus != 0 && addStatus != MemberAlreadyExists)
                {
                    throw new HostOperationException(
                        $"Konto {leaf} zostało utworzone, ale dodanie do grupy {GroupName()} nie powiodło się (NetAPI {addStatus}). Dodaj je ręcznie na liście.");
                }
            }
            catch (HostOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new HostOperationException(
                    $"Konto {leaf} zostało utworzone, ale dodanie do grupy {GroupName()} nie powiodło się: {exception.Message}",
                    exception);
            }
        }, cancellationToken);

    public Task SetLocalPasswordAsync(string userName, string password, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException("Hasło można zmienić tylko dla konta lokalnego tego komputera.");
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException("Podaj nazwę konta.");
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new HostOperationException("Podaj nowe hasło.");
            }

            if (ReadLocalFlags(leaf) is null)
            {
                throw new HostOperationException($"Nie znaleziono konta lokalnego {leaf}.");
            }

            var info = new NetApi.UserInfo1003 { Password = password };
            var status = NetApi.NetUserSetInfo(null, leaf, 1003, ref info, out _);
            switch (status)
            {
                case 0:
                    return;
                case UserNameNotFound:
                    throw new HostOperationException($"Nie znaleziono konta lokalnego {leaf}.");
                case PasswordTooShort:
                case PasswordRejected:
                case PasswordRestriction:
                    throw new HostOperationException("Hasło nie spełnia wymagań polityki haseł tego komputera.");
                case AccessDenied:
                    throw new HostOperationException("Brak uprawnień do zmiany hasła. Uruchom BetterRDP jako administrator.");
                default:
                    throw new HostOperationException($"Zmiana hasła konta {leaf} nie powiodła się (NetAPI {status}).");
            }
        }, cancellationToken);

    private static RdpUser Describe(string accountName, CancellationToken cancellationToken)
    {
        var (domain, leaf) = Split(accountName);
        var isLocal = domain.Length == 0 || IsMachineName(domain);
        if (!isLocal)
        {
            return new RdpUser(accountName, IsLocal: false, IsStatusKnown: false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var flags = ReadLocalFlags(leaf);
        if (flags is null)
        {
            // A nested group, alias, or an account the SAM cannot resolve.
            return new RdpUser(accountName, IsStatusKnown: false);
        }

        var value = flags.Value;
        return new RdpUser(
            accountName,
            IsLocal: true,
            IsEnabled: (value & UfAccountDisable) == 0,
            IsLockedOut: (value & UfLockout) != 0,
            PasswordExpired: (value & UfPasswordExpired) != 0 && (value & UfDontExpirePassword) == 0,
            PasswordNeverExpires: (value & UfDontExpirePassword) != 0);
    }

    private static int? ReadLocalFlags(string account)
    {
        var status = NetApi.NetUserGetInfo(null, account, 1, out var buffer);
        if (status != 0)
        {
            return null;
        }

        try
        {
            var info = Marshal.PtrToStructure<NetApi.UserInfo1>(buffer);
            return info.Flags;
        }
        finally
        {
            NetApi.NetApiBufferFree(buffer);
        }
    }

    private static bool IsGroupMember(string account)
    {
        var (domain, leaf) = Split(account);
        var targetDomain = domain.Length == 0 || IsMachineName(domain) ? Environment.MachineName : domain;

        return ReadMemberNames().Any(member =>
        {
            var (memberDomain, memberLeaf) = Split(member);
            var otherDomain = memberDomain.Length == 0 || IsMachineName(memberDomain)
                ? Environment.MachineName
                : memberDomain;
            return string.Equals(otherDomain, targetDomain, StringComparison.OrdinalIgnoreCase)
                && string.Equals(memberLeaf, leaf, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static List<string> ReadMemberNames()
    {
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
            var names = new List<string>(read);
            var stride = IntPtr.Size;
            for (var index = 0; index < read; index++)
            {
                var namePointer = Marshal.ReadIntPtr(buffer, index * stride);
                var name = Marshal.PtrToStringUni(namePointer);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                NetApi.NetApiBufferFree(buffer);
            }
        }
    }

    private static string Qualified(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new HostOperationException("Podaj nazwę konta.");
        }

        var account = userName.Trim();
        return account.Contains('\\') ? account : $@"{Environment.MachineName}\{account}";
    }

    private static bool IsMachineName(string value)
        => string.Equals(value, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, ".", StringComparison.Ordinal);

    private static (string Domain, string Leaf) Split(string account)
    {
        var value = account.Trim();
        var slash = value.LastIndexOf('\\');
        return slash >= 0
            ? (value[..slash], value[(slash + 1)..])
            : (string.Empty, value);
    }

    private static string GroupName()
    {
        var account = (NTAccount)new SecurityIdentifier(RemoteDesktopUsersSid).Translate(typeof(NTAccount));
        var value = account.Value;
        var slash = value.LastIndexOf('\\');
        return slash >= 0 ? value[(slash + 1)..] : value;
    }

    private static class NetApi
    {
        internal const int UserPrivUser = 1;
        internal const int UfScript = 0x0001;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct LocalGroupMember
        {
            public string DomainAndName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct UserInfo1
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Name;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Password;

            public int PasswordAge;
            public int Privilege;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? HomeDirectory;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Comment;

            public int Flags;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? ScriptPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct UserInfo1003
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Password;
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

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetLocalGroupDelMembers(
            string? serverName,
            string groupName,
            int level,
            ref LocalGroupMember buffer,
            int totalEntries);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetUserGetInfo(
            string? serverName,
            string userName,
            int level,
            out IntPtr buffer);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetUserAdd(
            string? serverName,
            int level,
            ref UserInfo1 buffer,
            out int parameterError);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetUserSetInfo(
            string? serverName,
            string userName,
            int level,
            ref UserInfo1003 buffer,
            out int parameterError);

        [DllImport("Netapi32.dll")]
        internal static extern int NetApiBufferFree(IntPtr buffer);
    }
}
