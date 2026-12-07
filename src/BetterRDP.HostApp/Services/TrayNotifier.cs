using H.NotifyIcon;
using H.NotifyIcon.Core;

namespace BetterRDP.HostApp.Services;

public sealed class TrayNotifier : ITrayNotifier
{
    private TaskbarIcon? _icon;

    public void Attach(TaskbarIcon icon) => _icon = icon;

    public void Show(string title, string message, NotificationIcon icon = NotificationIcon.Info)
    {
        if (_icon is null || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            _icon.ShowNotification(
                string.IsNullOrWhiteSpace(title) ? "BetterRDP" : title.Trim(),
                message.Trim(),
                icon,
                respectQuietTime: true,
                realtime: true);
        }
        catch
        {
            // Balloon tips can fail when the shell is restarting; ignore.
        }
    }
}
