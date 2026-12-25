using System.Runtime.InteropServices;
using System.Security.Principal;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Users;

public sealed class RemoteDesktopUsersDirectory : IRdpUserDirectory
{
    private const string RemoteDesktopUsersSid = "S-1-5-32-555";
    private const string AdministratorsSid = "S-1-5-32-544";

    // NetAPI / Win32 results we translate to readable host messages.
    private const int AccessDenied = 5;
    private const int MemberAlreadyExists = 1378;
    private const int MemberNotInGroup = 1377;
    private const int UserNameNotFound = 2221;
    private const int UserAlreadyExists = 2224;
    private const int PasswordTooShort = 2245;
    private const int PasswordRestriction = 1325;

    // usri*_flags bits from lmaccess.h.
    private const int UfAccountDisable = 0x0002;
    private const int UfLockout = 0x0010;
    private const int UfDontExpirePassword = 0x10000;
    private const int UfPasswordExpired = 0x00800000;

    public Task<string> GetGroupNameAsync(CancellationToken cancellationToken)
        => Task.Run(() => GroupName(RemoteDesktopUsersSid), cancellationToken);

    public Task<bool> CanManageAsync(CancellationToken cancellationToken)
        => Task.Run(IsCurrentProcessElevated, cancellationToken);

    public Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var adminMembers = ReadLocalAdministratorLeaves();
            var users = ReadMemberNames(RemoteDesktopUsersSid)
                .Select(name => Describe(name, adminMembers, cancellationToken))
                .ToList();

            users.Sort((left, right) => string.Compare(
                left.DisplayName,
                right.DisplayName,
                StringComparison.CurrentCultureIgnoreCase));
            return (IReadOnlyList<RdpUser>)users;
        }, cancellationToken);

    public Task AddMemberAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCanManage();
            var account = Qualified(userName);

            AddToGroup(
                RemoteDesktopUsersSid,
                account,
                alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", account),
                    ("group", GroupName(RemoteDesktopUsersSid))));
        }, cancellationToken);

    public Task RemoveMemberAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCanManage();
            var account = Qualified(userName);

            RemoveFromGroup(
                RemoteDesktopUsersSid,
                account,
                missingMessage: L.Format(
                    "users.group.notmember",
                    ("account", account),
                    ("group", GroupName(RemoteDesktopUsersSid))));
        }, cancellationToken);

    public Task<RdpAccountLookup> LookupAccountAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var trimmed = (userName ?? string.Empty).Trim();
            if (TryParseUpn(trimmed, out var upn))
            {
                if (!PrincipalExistsUpn(upn))
                {
                    return RdpAccountLookup.NotFound;
                }

                return IsGroupMember(RemoteDesktopUsersSid, upn)
                    ? RdpAccountLookup.Member
                    : RdpAccountLookup.NotMember;
            }

            var (domain, leaf) = Split(trimmed);
            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            var isForeignDomain = domain.Length > 0 && !IsMachineName(domain);
            if (isForeignDomain)
            {
                if (!PrincipalExists(domain, leaf))
                {
                    return RdpAccountLookup.NotFound;
                }
            }
            else if (ReadLocalFlags(leaf) is null && !LocalPrincipalExists(leaf))
            {
                return RdpAccountLookup.NotFound;
            }

            var membershipName = isForeignDomain ? $@"{domain}\{leaf}" : leaf;
            return IsGroupMember(RemoteDesktopUsersSid, membershipName)
                ? RdpAccountLookup.Member
                : RdpAccountLookup.NotMember;
        }, cancellationToken);

    public Task<LocalUserCreateResult> CreateLocalUserAndGrantRdpAsync(
        string userName,
        string password,
        RdpAccessLevel accessLevel,
        CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCanManage();
            if (!Enum.IsDefined(accessLevel))
            {
                throw new HostOperationException(L.Get("users.access.unknown"));
            }

            var (_, leaf) = Split(userName);
            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            if (leaf.Contains('\\') || leaf.Contains('/'))
            {
                throw new HostOperationException(L.Get("users.account.nodomain"));
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new HostOperationException(L.Get("users.password.newrequired"));
            }

            if (ReadLocalFlags(leaf) is not null)
            {
                throw new HostOperationException(L.Format("users.account.exists", ("leaf", leaf)));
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
                    throw new HostOperationException(L.Format("users.account.exists", ("leaf", leaf)));
                case PasswordTooShort:
                case PasswordRestriction:
                    throw new HostOperationException(L.Get("users.password.policy"));
                case AccessDenied:
                    throw new HostOperationException(L.Get("users.create.denied"));
                default:
                    throw new HostOperationException(
                        L.Format("users.create.failed", ("leaf", leaf), ("status", status)));
            }

            return GrantAfterCreate(leaf, accessLevel);
        }, cancellationToken);

    public Task GrantRdpAccessAsync(
        string userName,
        RdpAccessLevel accessLevel,
        CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCanManage();
            if (!Enum.IsDefined(accessLevel))
            {
                throw new HostOperationException(L.Get("users.access.unknown"));
            }

            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException(L.Get("users.grant.localonly"));
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            if (ReadLocalFlags(leaf) is null)
            {
                throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
            }

            var qualified = $@"{Environment.MachineName}\{leaf}";
            if (!IsGroupMember(RemoteDesktopUsersSid, leaf))
            {
                AddToGroup(
                    RemoteDesktopUsersSid,
                    qualified,
                    alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", qualified),
                    ("group", GroupName(RemoteDesktopUsersSid))));
            }

            if (accessLevel == RdpAccessLevel.Administrator
                && !IsGroupMember(AdministratorsSid, leaf))
            {
                AddToGroup(
                    AdministratorsSid,
                    qualified,
                    alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", qualified),
                    ("group", GroupName(AdministratorsSid))));
            }
        }, cancellationToken);

    private static LocalUserCreateResult GrantAfterCreate(string leaf, RdpAccessLevel accessLevel)
    {
        var qualified = $@"{Environment.MachineName}\{leaf}";
        var wantAdmin = accessLevel == RdpAccessLevel.Administrator;
        try
        {
            AddToGroup(
                RemoteDesktopUsersSid,
                qualified,
                alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", qualified),
                    ("group", GroupName(RemoteDesktopUsersSid))));
        }
        catch (Exception exception)
        {
            var detail = exception is HostOperationException host
                ? host.Message
                : exception.Message;
            return new LocalUserCreateResult(
                leaf,
                AccountCreated: true,
                RdpGroupGranted: false,
                AdminGroupGranted: wantAdmin ? false : null,
                ErrorMessage: L.Format(
                    "users.create.rdpfailed",
                    ("leaf", leaf),
                    ("detail", detail)));
        }

        if (!wantAdmin)
        {
            return new LocalUserCreateResult(leaf, true, true, AdminGroupGranted: null, ErrorMessage: null);
        }

        try
        {
            AddToGroup(
                AdministratorsSid,
                qualified,
                alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", qualified),
                    ("group", GroupName(AdministratorsSid))));
            return new LocalUserCreateResult(leaf, true, true, AdminGroupGranted: true, ErrorMessage: null);
        }
        catch (Exception exception)
        {
            var detail = exception is HostOperationException host
                ? host.Message
                : exception.Message;
            return new LocalUserCreateResult(
                leaf,
                AccountCreated: true,
                RdpGroupGranted: true,
                AdminGroupGranted: false,
                ErrorMessage: L.Format(
                    "users.create.adminfailed",
                    ("leaf", leaf),
                    ("detail", detail)));
        }
    }

    public Task SetLocalPasswordAsync(string userName, string password, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException(L.Get("users.password.localonly"));
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new HostOperationException(L.Get("users.password.required"));
            }

            EnsureCanManage();

            if (ReadLocalFlags(leaf) is null)
            {
                throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
            }

            var info = new NetApi.UserInfo1003 { Password = password };
            var status = NetApi.NetUserSetInfo(null, leaf, 1003, ref info, out _);
            switch (status)
            {
                case 0:
                    return;
                case UserNameNotFound:
                    throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
                case PasswordTooShort:
                case PasswordRestriction:
                    throw new HostOperationException(L.Get("users.password.policy"));
                case AccessDenied:
                    throw new HostOperationException(L.Get("users.password.denied"));
                default:
                    throw new HostOperationException(
                        L.Format("users.password.failed", ("leaf", leaf), ("status", status)));
            }
        }, cancellationToken);

    public Task SetAccessLevelAsync(string userName, RdpAccessLevel accessLevel, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enum.IsDefined(accessLevel))
            {
                throw new HostOperationException(L.Get("users.access.unknown"));
            }

            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException(L.Get("users.access.localonly"));
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            EnsureCanManage();

            if (ReadLocalFlags(leaf) is null)
            {
                throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
            }

            if (!IsGroupMember(RemoteDesktopUsersSid, leaf))
            {
                throw new HostOperationException(
                    L.Format(
                        "users.access.notmember",
                        ("leaf", leaf),
                        ("group", GroupName(RemoteDesktopUsersSid))));
            }

            var qualified = $@"{Environment.MachineName}\{leaf}";
            var isAdmin = IsGroupMember(AdministratorsSid, leaf);
            if (accessLevel == RdpAccessLevel.Administrator)
            {
                if (!isAdmin)
                {
                    AddToGroup(
                        AdministratorsSid,
                        qualified,
                        alreadyMemberMessage: L.Format(
                    "users.group.already",
                    ("account", qualified),
                    ("group", GroupName(AdministratorsSid))));
                }

                return;
            }

            if (!isAdmin)
            {
                return;
            }

            EnsureNotLastLocalAdministrator(leaf);
            RemoveFromGroup(
                AdministratorsSid,
                qualified,
                missingMessage: L.Format(
                    "users.group.notmember",
                    ("account", qualified),
                    ("group", GroupName(AdministratorsSid))));
        }, cancellationToken);

    private static RdpUser Describe(
        string accountName,
        HashSet<string> localAdministratorLeaves,
        CancellationToken cancellationToken)
    {
        var (domain, leaf) = Split(accountName);
        var isLocal = domain.Length == 0 || IsMachineName(domain);
        var accessLevel = isLocal && localAdministratorLeaves.Contains(leaf)
            ? RdpAccessLevel.Administrator
            : RdpAccessLevel.User;

        if (!isLocal)
        {
            return new RdpUser(accountName, IsLocal: false, IsStatusKnown: false, AccessLevel: accessLevel);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var flags = ReadLocalFlags(leaf);
        if (flags is null)
        {
            // A nested group, alias, or an account the SAM cannot resolve.
            return new RdpUser(accountName, IsStatusKnown: false, AccessLevel: accessLevel);
        }

        var value = flags.Value;
        return new RdpUser(
            accountName,
            IsLocal: true,
            IsEnabled: (value & UfAccountDisable) == 0,
            IsLockedOut: (value & UfLockout) != 0,
            PasswordExpired: (value & UfPasswordExpired) != 0 && (value & UfDontExpirePassword) == 0,
            PasswordNeverExpires: (value & UfDontExpirePassword) != 0,
            AccessLevel: accessLevel);
    }

    private static void EnsureNotLastLocalAdministrator(string leaf)
    {
        var admins = ReadLocalAdministratorLeaves();
        if (admins.Count <= 1 && admins.Contains(leaf))
        {
            throw new HostOperationException(L.Get("users.access.lastadmin"));
        }
    }

    private static HashSet<string> ReadLocalAdministratorLeaves()
    {
        var leaves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in ReadMemberNames(AdministratorsSid))
        {
            var (domain, leaf) = Split(member);
            if ((domain.Length == 0 || IsMachineName(domain))
                && !string.IsNullOrWhiteSpace(leaf)
                && ReadLocalFlags(leaf) is not null)
            {
                leaves.Add(leaf);
            }
        }

        return leaves;
    }

    private static void AddToGroup(string groupSid, string account, string alreadyMemberMessage)
    {
        var info = new NetApi.LocalGroupMember { DomainAndName = account };
        var status = NetApi.NetLocalGroupAddMembers(null, GroupName(groupSid), 3, ref info, 1);
        switch (status)
        {
            case 0:
            case MemberAlreadyExists when groupSid == AdministratorsSid:
                return;
            case MemberAlreadyExists:
                throw new HostOperationException(alreadyMemberMessage);
            case UserNameNotFound:
                throw new HostOperationException(L.Format("users.group.notfound", ("account", account)));
            case AccessDenied:
                throw new HostOperationException(L.Get("users.group.denied"));
            default:
                throw new HostOperationException(
                    L.Format("users.group.addfailed", ("account", account), ("status", status)));
        }
    }

    private static void RemoveFromGroup(string groupSid, string account, string missingMessage)
    {
        var info = new NetApi.LocalGroupMember { DomainAndName = account };
        var status = NetApi.NetLocalGroupDelMembers(null, GroupName(groupSid), 3, ref info, 1);
        switch (status)
        {
            case 0:
                return;
            case MemberNotInGroup:
                throw new HostOperationException(missingMessage);
            case UserNameNotFound:
                throw new HostOperationException(L.Format("users.account.notfound", ("account", account)));
            case AccessDenied:
                throw new HostOperationException(L.Get("users.group.denied"));
            default:
                throw new HostOperationException(
                    L.Format("users.group.removefailed", ("account", account), ("status", status)));
        }
    }

    public Task SetLocalAccountStateAsync(
        string userName,
        bool enabled,
        bool passwordNeverExpires,
        CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCanManage();
            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException(L.Get("users.state.localonly"));
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            var flags = ReadLocalFlags(leaf)
                ?? throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));

            const int ufAccountDisable = 0x0002;
            const int ufDontExpirePasswd = 0x10000;
            if (enabled)
            {
                flags &= ~ufAccountDisable;
            }
            else
            {
                flags |= ufAccountDisable;
            }

            if (passwordNeverExpires)
            {
                flags |= ufDontExpirePasswd;
            }
            else
            {
                flags &= ~ufDontExpirePasswd;
            }

            var info = new NetApi.UserInfo1008 { Flags = flags };
            var status = NetApi.NetUserSetInfo(null, leaf, 1008, ref info, out _);
            if (status != 0)
            {
                throw status switch
                {
                    AccessDenied => new HostOperationException(L.Get("users.account.denied")),
                    UserNameNotFound => new HostOperationException(
                        L.Format("users.account.localmissing", ("leaf", leaf))),
                    _ => new HostOperationException(
                        L.Format("users.state.failed", ("leaf", leaf), ("status", status)))
                };
            }
        }, cancellationToken);

    public Task DeleteLocalUserAsync(string userName, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domain, leaf) = Split(userName);
            if (domain.Length > 0 && !IsMachineName(domain))
            {
                throw new HostOperationException(L.Get("users.delete.localonly"));
            }

            if (string.IsNullOrWhiteSpace(leaf))
            {
                throw new HostOperationException(L.Get("users.account.required"));
            }

            EnsureCanManage();

            if (ReadLocalFlags(leaf) is null)
            {
                throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
            }

            if (string.Equals(Environment.UserName, leaf, StringComparison.OrdinalIgnoreCase))
            {
                throw new HostOperationException(L.Get("users.delete.self"));
            }

            if (IsGroupMember(AdministratorsSid, leaf))
            {
                var admins = ReadLocalAdministratorLeaves();
                if (admins.Count <= 1 && admins.Contains(leaf))
                {
                    throw new HostOperationException(L.Get("users.delete.lastadmin"));
                }
            }

            var status = NetApi.NetUserDel(null, leaf);
            switch (status)
            {
                case 0:
                    return;
                case UserNameNotFound:
                    throw new HostOperationException(L.Format("users.account.localmissing", ("leaf", leaf)));
                case AccessDenied:
                    throw new HostOperationException(L.Get("users.delete.denied"));
                default:
                    throw new HostOperationException(
                        L.Format("users.delete.failed", ("leaf", leaf), ("status", status)));
            }
        }, cancellationToken);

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

    private static bool IsGroupMember(string groupSid, string account)
    {
        var (domain, leaf) = Split(account);
        var targetDomain = domain.Length == 0 || IsMachineName(domain) ? Environment.MachineName : domain;

        return ReadMemberNames(groupSid).Any(member =>
        {
            var (memberDomain, memberLeaf) = Split(member);
            var otherDomain = memberDomain.Length == 0 || IsMachineName(memberDomain)
                ? Environment.MachineName
                : memberDomain;
            return string.Equals(otherDomain, targetDomain, StringComparison.OrdinalIgnoreCase)
                && string.Equals(memberLeaf, leaf, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// A member can be a local group instead of a user account; NetUserGetInfo returns
    /// nothing for those, so resolve the name to a SID before declaring it missing.
    /// </summary>
    private static bool LocalPrincipalExists(string account)
        => PrincipalExists(Environment.MachineName, account);

    private static bool PrincipalExists(string domain, string account)
    {
        try
        {
            _ = new NTAccount(domain, account).Translate(typeof(SecurityIdentifier));
            return true;
        }
        catch (IdentityNotMappedException)
        {
            return false;
        }
        catch (SystemException)
        {
            return false;
        }
    }

    private static List<string> ReadMemberNames(string groupSid)
    {
        var group = GroupName(groupSid);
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
            throw new HostOperationException(
                L.Format("users.group.readfailed", ("group", group), ("status", status)));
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

    private static void EnsureCanManage()
    {
        if (!IsCurrentProcessElevated())
        {
            throw new HostOperationException(L.Get("users.manage.denied"));
        }
    }

    private static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string Qualified(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new HostOperationException(L.Get("users.account.required"));
        }

        var account = userName.Trim();
        if (TryParseUpn(account, out var upn))
        {
            return upn;
        }

        return account.Contains('\\') ? account : $@"{Environment.MachineName}\{account}";
    }

    private static bool TryParseUpn(string account, out string upn)
    {
        upn = account.Trim();
        return upn.Contains('@', StringComparison.Ordinal) && !upn.Contains('\\');
    }

    private static bool PrincipalExistsUpn(string upn)
    {
        try
        {
            _ = new NTAccount(upn).Translate(typeof(SecurityIdentifier));
            return true;
        }
        catch (IdentityNotMappedException)
        {
            return false;
        }
        catch (SystemException)
        {
            return false;
        }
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

    private static string GroupName(string sid)
    {
        var account = (NTAccount)new SecurityIdentifier(sid).Translate(typeof(NTAccount));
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
        internal static extern int NetUserDel(
            string? serverName,
            string userName);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct UserInfo1008
        {
            public int Flags;
        }

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetUserSetInfo(
            string? serverName,
            string userName,
            int level,
            ref UserInfo1003 buffer,
            out int parameterError);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetUserSetInfo(
            string? serverName,
            string userName,
            int level,
            ref UserInfo1008 buffer,
            out int parameterError);

        [DllImport("Netapi32.dll")]
        internal static extern int NetApiBufferFree(IntPtr buffer);
    }
}
