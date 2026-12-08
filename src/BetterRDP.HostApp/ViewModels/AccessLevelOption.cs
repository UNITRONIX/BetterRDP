using System.ComponentModel;
using BetterRDP.Core.Models;

namespace BetterRDP.HostApp.ViewModels;

public sealed class AccessLevelOption : INotifyPropertyChanged
{
    private AccessLevelOption(RdpAccessLevel level) => Level = level;

    public static IReadOnlyList<AccessLevelOption> All { get; } = CreateAll();

    public RdpAccessLevel Level { get; }

    public string Label => RdpUserStatus.RoleText(Level);

    public string Description => RdpUserStatus.RoleDescription(Level);

    public event PropertyChangedEventHandler? PropertyChanged;

    public static AccessLevelOption From(RdpAccessLevel level)
        => All.First(option => option.Level == level);

    public override string ToString() => Label;

    private static AccessLevelOption[] CreateAll()
    {
        var options = new[]
        {
            new AccessLevelOption(RdpAccessLevel.User),
            new AccessLevelOption(RdpAccessLevel.Administrator)
        };

        L.Current.LanguageChanged += (_, _) =>
        {
            foreach (var option in options)
            {
                option.PropertyChanged?.Invoke(option, new PropertyChangedEventArgs(nameof(Label)));
                option.PropertyChanged?.Invoke(option, new PropertyChangedEventArgs(nameof(Description)));
            }
        };

        return options;
    }
}
