using H.NotifyIcon.Core;

namespace BetterRDP.HostApp.Services;

public interface ITrayNotifier
{
    void Show(string title, string message, NotificationIcon icon = NotificationIcon.Info);
}
