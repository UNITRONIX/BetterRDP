using BetterRDP.Core.Models;
using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace BetterRDP.HostApp.Views;

public sealed partial class UsersPage : Page
{
    public UsersPage(UsersViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public UsersViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Add_Click(object sender, RoutedEventArgs e) => await AddAsync();

    private async void Create_Click(object sender, RoutedEventArgs e) => await CreateAsync();

    private async void UserBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.IsCreateMode)
        {
            await CreateAsync();
        }
        else
        {
            await AddAsync();
        }
    }

    private async Task AddAsync()
    {
        await ViewModel.AddExistingAsync(UserBox.Text);
        if (!ViewModel.HasError)
        {
            UserBox.Text = string.Empty;
        }
    }

    private async Task CreateAsync()
    {
        var password = NewUserPasswordBox.Password;
        var confirmation = NewUserConfirmBox.Password;
        await ViewModel.CreateLocalUserAsync(UserBox.Text, password, confirmation);
        if (!ViewModel.HasError)
        {
            UserBox.Text = string.Empty;
            NewUserPasswordBox.Password = string.Empty;
            NewUserConfirmBox.Password = string.Empty;
        }
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ResolveUser(sender) is not { } user)
        {
            return;
        }

        var confirmed = await ConfirmAsync(
            "Usunąć z grupy Pulpitu zdalnego?",
            $"{user.AccountName} straci prawo do logowania przez pulpit zdalny. Konto w systemie zostanie — nie zostanie usunięte.");
        if (confirmed)
        {
            await ViewModel.RemoveAsync(user);
        }
    }

    private async void SetPassword_Click(object sender, RoutedEventArgs e)
    {
        if (ResolveUser(sender) is not { CanManagePassword: true } user)
        {
            return;
        }

        var passwordBox = new PasswordBox
        {
            Header = "Nowe hasło",
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = "Nowe hasło"
        };
        var confirmationBox = new PasswordBox
        {
            Header = "Powtórz hasło",
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = "Powtórz hasło"
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(passwordBox);
        panel.Children.Add(confirmationBox);

        var dialog = new ContentDialog
        {
            Title = $"Zmień hasło · {user.AccountName}",
            Content = panel,
            PrimaryButtonText = "Zmień hasło",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            passwordBox.Password = string.Empty;
            confirmationBox.Password = string.Empty;
            return;
        }

        await ViewModel.SetPasswordAsync(user, passwordBox.Password, confirmationBox.Password);
        passwordBox.Password = string.Empty;
        confirmationBox.Password = string.Empty;
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = "Kontynuuj",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>
    /// Menu flyout items live in their own popup root, so the row is read from Tag first
    /// and DataContext is used as a fallback.
    /// </summary>
    private static RdpUser? ResolveUser(object sender) => sender switch
    {
        FrameworkElement { Tag: RdpUser fromTag } => fromTag,
        FrameworkElement { DataContext: RdpUser fromContext } => fromContext,
        _ => null
    };
}
