namespace BetterRDP.Core.Connector;

/// <summary>
/// Windows logon name parsed from the console form. Accepts DOMAIN\user,
/// .\user, user@domain and a bare user name.
/// </summary>
public sealed record ConnectorAccount(string UserName, string Domain)
{
    public string Canonical
    {
        get
        {
            if (!string.IsNullOrEmpty(Domain)) return Domain + "\\" + UserName;
            return UserName;
        }
    }

    public string ThrottleKey => Canonical.Trim().ToLowerInvariant();

    public string DisplayUser
    {
        get
        {
            if (UserName.Contains('@')) return UserName[..UserName.IndexOf('@')];
            return UserName;
        }
    }

    public static ConnectorAccount Parse(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return new ConnectorAccount(string.Empty, string.Empty);

        var slash = trimmed.IndexOf('\\');
        if (slash >= 0)
        {
            var domain = trimmed[..slash].Trim();
            var user = trimmed[(slash + 1)..].Trim();
            if (domain == ".") domain = string.Empty;
            return new ConnectorAccount(user, domain);
        }

        return new ConnectorAccount(trimmed, string.Empty);
    }
}

public static class ConnectorAccessPolicy
{
    private static readonly char[] Separators = { ',', ';', '\r', '\n' };

    public static IReadOnlyList<string> ParseAllowedAccounts(string? allowedAccounts)
    {
        if (string.IsNullOrWhiteSpace(allowedAccounts))
            return Array.Empty<string>();
        return allowedAccounts
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(entry => entry.Length > 0)
            .ToArray();
    }

    public static bool IsAllowed(ConnectorAccount account, string? allowedAccounts)
    {
        var entries = ParseAllowedAccounts(allowedAccounts);
        if (entries.Count == 0)
            return true;

        foreach (var entry in entries)
        {
            var allowed = ConnectorAccount.Parse(entry);
            if (allowed.UserName.Length == 0)
                continue;

            if (!MatchesUser(account, allowed.UserName))
                continue;

            if (allowed.Domain.Length > 0)
            {
                var requestedDomain = RequestedDomain(account);
                if (!string.Equals(allowed.Domain, requestedDomain, StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            return true;
        }

        return false;
    }

    private static bool MatchesUser(ConnectorAccount account, string allowedUser)
    {
        if (string.Equals(account.UserName, allowedUser, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(account.DisplayUser, allowedUser, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static string RequestedDomain(ConnectorAccount account)
    {
        if (account.Domain.Length > 0)
            return account.Domain;
        var at = account.UserName.IndexOf('@');
        return at >= 0 ? account.UserName[(at + 1)..] : string.Empty;
    }
}

public sealed class ConnectorLoginThrottle
{
    public const int DefaultMaxFailures = 5;
    public static readonly TimeSpan DefaultFailureWindow = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultLockout = TimeSpan.FromMinutes(1);

    private readonly int _maxFailures;
    private readonly TimeSpan _failureWindow;
    private readonly TimeSpan _lockout;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _blockedUntil = new(StringComparer.Ordinal);

    public ConnectorLoginThrottle(
        int maxFailures = DefaultMaxFailures,
        TimeSpan? failureWindow = null,
        TimeSpan? lockout = null,
        TimeProvider? timeProvider = null)
    {
        _maxFailures = Math.Max(1, maxFailures);
        _failureWindow = failureWindow ?? DefaultFailureWindow;
        _lockout = lockout ?? DefaultLockout;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsBlocked(string? accountKey, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        var key = Normalize(accountKey);
        if (key.Length == 0) return false;
        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            if (_blockedUntil.TryGetValue(key, out var until))
            {
                if (until > now)
                {
                    retryAfter = until - now;
                    return true;
                }
                _blockedUntil.Remove(key);
                _failures.Remove(key);
            }

            if (_failures.TryGetValue(key, out var attempts))
            {
                Prune(attempts, now);
                if (attempts.Count == 0) _failures.Remove(key);
            }
        }

        return false;
    }

    public void RecordFailure(string? accountKey)
    {
        var key = Normalize(accountKey);
        if (key.Length == 0) return;
        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            if (!_failures.TryGetValue(key, out var attempts))
            {
                attempts = new List<DateTimeOffset>();
                _failures[key] = attempts;
            }

            Prune(attempts, now);
            attempts.Add(now);
            if (attempts.Count >= _maxFailures)
            {
                _blockedUntil[key] = now + _lockout;
                attempts.Clear();
            }
        }
    }

    public void RecordSuccess(string? accountKey)
    {
        var key = Normalize(accountKey);
        if (key.Length == 0) return;
        lock (_sync)
        {
            _failures.Remove(key);
            _blockedUntil.Remove(key);
        }
    }

    private void Prune(List<DateTimeOffset> attempts, DateTimeOffset now)
    {
        var threshold = now - _failureWindow;
        attempts.RemoveAll(timestamp => timestamp <= threshold);
    }

    private static string Normalize(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant();
}
