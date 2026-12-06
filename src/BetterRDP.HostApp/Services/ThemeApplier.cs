using BetterRDP.Core.Models;
using Microsoft.UI.Xaml;

namespace BetterRDP.HostApp.Services;

public interface IThemeApplier
{
    void Attach(Window window);

    void Apply(AppTheme theme);
}

public sealed class ThemeApplier : IThemeApplier
{
    private Window? _window;

    public void Attach(Window window) => _window = window;

    public void Apply(AppTheme theme)
    {
        if (_window?.Content is FrameworkElement element)
        {
            element.RequestedTheme = theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }
}
