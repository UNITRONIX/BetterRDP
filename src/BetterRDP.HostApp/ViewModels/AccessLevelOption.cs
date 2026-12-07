using BetterRDP.Core.Models;

namespace BetterRDP.HostApp.ViewModels;

public sealed record AccessLevelOption(RdpAccessLevel Level, string Label, string Description)
{
    public static IReadOnlyList<AccessLevelOption> All { get; } =
    [
        new(
            RdpAccessLevel.User,
            RdpUserStatus.RoleText(RdpAccessLevel.User),
            RdpUserStatus.RoleDescription(RdpAccessLevel.User)),
        new(
            RdpAccessLevel.Administrator,
            RdpUserStatus.RoleText(RdpAccessLevel.Administrator),
            RdpUserStatus.RoleDescription(RdpAccessLevel.Administrator))
    ];

    public static AccessLevelOption From(RdpAccessLevel level)
        => All.First(option => option.Level == level);

    public override string ToString() => Label;
}
