using H.NotifyIcon;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace BetterRDP.HostApp.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Action _show;
    private readonly Action _exit;
    private readonly string _iconPath;
    private TaskbarIcon? _icon;
    private bool _disposed;

    public TrayIconService(string iconPath, Action show, Action exit)
    {
        _iconPath = iconPath;
        _show = show;
        _exit = exit;
    }

    public void Create()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var show = new XamlUICommand();
        show.ExecuteRequested += (_, _) => _show();
        var exit = new XamlUICommand();
        exit.ExecuteRequested += (_, _) => _exit();

        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Pokaż", Command = show });
        menu.Items.Add(new MenuFlyoutItem { Text = "Zamknij aplikację", Command = exit });

        var icon = new TaskbarIcon
        {
            ToolTipText = "BetterRDP",
            Icon = new System.Drawing.Icon(_iconPath),
            NoLeftClickDelay = true,
            LeftClickCommand = show,
            DoubleClickCommand = show,
            ContextFlyout = menu
        };
        icon.ForceCreate(enablesEfficiencyMode: false);
        _icon = icon;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon?.Dispose();
        _icon = null;
    }
}
