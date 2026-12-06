using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterRDP.HostApp.Controls;

public sealed partial class StatusTile : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(StatusTile),
        new PropertyMetadata("", (sender, args) => ((StatusTile)sender).TitleText.Text = args.NewValue as string ?? ""));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(string),
        typeof(StatusTile),
        new PropertyMetadata("", (sender, args) => ((StatusTile)sender).ValueText.Text = args.NewValue as string ?? ""));

    public StatusTile() => InitializeComponent();

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }
}
