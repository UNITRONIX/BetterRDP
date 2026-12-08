namespace BetterRDP.Core.Models;

public enum EngineCollisionSeverity
{
    None = 0,
    /// <summary>Leftover tools/files — install may still proceed after user review.</summary>
    Warning = 1,
    /// <summary>Active foreign wrapper or on-disk termsrv patch — Install/Enable blocked.</summary>
    Blocking = 2
}

public sealed record EngineCollisionFinding(
    string Code,
    string Message,
    EngineCollisionSeverity Severity);

public sealed class EngineCollisionReport
{
    public static EngineCollisionReport Empty { get; } = new([]);

    public EngineCollisionReport(IEnumerable<EngineCollisionFinding> findings)
    {
        Findings = findings
            .OrderByDescending(f => f.Severity)
            .ThenBy(f => f.Code, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<EngineCollisionFinding> Findings { get; }

    public bool HasAny => Findings.Count > 0;

    public bool HasBlocking => Findings.Any(f => f.Severity == EngineCollisionSeverity.Blocking);

    public bool HasWarningOnly => HasAny && !HasBlocking;

    public string Summary
    {
        get
        {
            if (!HasAny)
            {
                return L.Get("engine.collision.clear");
            }

            return string.Join(" · ", Findings.Select(f => f.Message));
        }
    }
}
