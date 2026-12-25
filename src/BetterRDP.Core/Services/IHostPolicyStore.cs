using BetterRDP.Core.Policy;

namespace BetterRDP.Core.Services;

/// <summary>
/// Machine-wide policy storage shared by the GUI and the service. A missing or unreadable file must
/// produce safe defaults rather than an exception, because the service reads the policy before any
/// operator can react to a failure.
/// </summary>
public interface IHostPolicyStore
{
    bool Exists();

    HostPolicy Load();

    /// <summary>
    /// Normalizes then persists the policy, returning the warning keys worth showing the operator.
    /// </summary>
    IReadOnlyList<string> Save(HostPolicy policy, string? actor);
}
