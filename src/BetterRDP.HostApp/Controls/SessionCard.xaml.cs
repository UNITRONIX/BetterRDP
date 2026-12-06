using BetterRDP.Core.Models;
using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace BetterRDP.HostApp.Controls;

public sealed partial class SessionCard : UserControl
{
    public static readonly DependencyProperty SessionProperty = DependencyProperty.Register(
        nameof(Session),
        typeof(SessionItemViewModel),
        typeof(SessionCard),
        new PropertyMetadata(null, OnSessionChanged));

    public SessionCard() => InitializeComponent();

    public event EventHandler<SessionItemViewModel>? DisconnectRequested;

    public event EventHandler<SessionItemViewModel>? LogoffRequested;

    public event EventHandler<SessionItemViewModel>? MessageRequested;

    public SessionItemViewModel? Session
    {
        get => (SessionItemViewModel?)GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }

    private static void OnSessionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((SessionCard)sender).Apply(args.NewValue as SessionItemViewModel);

    private void Apply(SessionItemViewModel? session)
    {
        if (session is null)
        {
            return;
        }

        ProtocolText.Text = session.ProtocolLabel;
        StateText.Text = session.StateLabel;
        UserText.Text = session.UserName;
        DetailText.Text = session.Detail;
        CurrentBadge.Visibility = session.IsCurrent ? Visibility.Visible : Visibility.Collapsed;
        DisconnectItem.IsEnabled = session.CanDisconnect;
        MessageItem.IsEnabled = session.CanMessage;
        Header.Background = BrushFor(session);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (Session is not null)
        {
            DisconnectRequested?.Invoke(this, Session);
        }
    }

    private void Logoff_Click(object sender, RoutedEventArgs e)
    {
        if (Session is not null)
        {
            LogoffRequested?.Invoke(this, Session);
        }
    }

    private void Message_Click(object sender, RoutedEventArgs e)
    {
        if (Session is not null)
        {
            MessageRequested?.Invoke(this, Session);
        }
    }

    private static LinearGradientBrush BrushFor(SessionItemViewModel session)
    {
        if (session.State == SessionConnectState.Disconnected)
        {
            return Gradient(Color.FromArgb(255, 107, 114, 128), Color.FromArgb(255, 156, 163, 175));
        }

        return session.Protocol switch
        {
            SessionProtocol.Rdp => Gradient(Color.FromArgb(255, 15, 110, 107), Color.FromArgb(255, 62, 190, 182)),
            SessionProtocol.Console => Gradient(Color.FromArgb(255, 47, 111, 237), Color.FromArgb(255, 122, 167, 255)),
            _ => Gradient(Color.FromArgb(255, 92, 101, 112), Color.FromArgb(255, 139, 149, 161))
        };
    }

    private static LinearGradientBrush Gradient(Color start, Color end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = start, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = end, Offset = 1 });
        return brush;
    }
}
