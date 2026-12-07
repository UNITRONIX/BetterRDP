using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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

    private async void AddUser_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanManage || ViewModel.IsBusy)
        {
            return;
        }

        ViewModel.PrepareComposer();

        var userBox = new TextBox
        {
            Header = "Nazwa konta",
            PlaceholderText = "np. anna lub DOMENA\\konto"
        };
        var passwordBox = new PasswordBox
        {
            Header = "Hasło",
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = "Hasło nowego konta"
        };
        var confirmBox = new PasswordBox
        {
            Header = "Powtórz hasło",
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = "Powtórz hasło"
        };
        var roleBox = new ComboBox
        {
            Header = "Poziom uprawnień",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = ViewModel.AccessLevels,
            DisplayMemberPath = nameof(AccessLevelOption.Label),
            SelectedItem = ViewModel.ComposerAccessOption
        };
        var roleDescription = new TextBlock
        {
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Text = ViewModel.ComposerAccessOption.Description
        };
        roleBox.SelectionChanged += (_, _) =>
        {
            if (roleBox.SelectedItem is AccessLevelOption option)
            {
                ViewModel.ComposerAccessOption = option;
                roleDescription.Text = option.Description;
            }
        };

        var modeButtons = new RadioButtons { MaxColumns = 2 };
        modeButtons.Items.Add("Dodaj istniejące konto");
        modeButtons.Items.Add("Utwórz nowe konto lokalne");
        modeButtons.SelectedIndex = 0;

        var createFields = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        createFields.Children.Add(passwordBox);
        createFields.Children.Add(confirmBox);

        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(modeButtons);
        panel.Children.Add(userBox);
        panel.Children.Add(createFields);
        panel.Children.Add(roleBox);
        panel.Children.Add(roleDescription);

        var dialog = new ContentDialog
        {
            Title = "Dodaj użytkownika",
            Content = panel,
            PrimaryButtonText = "Dodaj",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        void SyncModeUi()
        {
            ViewModel.AddModeIndex = modeButtons.SelectedIndex;
            var createMode = modeButtons.SelectedIndex == 1;
            createFields.Visibility = createMode ? Visibility.Visible : Visibility.Collapsed;
            userBox.PlaceholderText = createMode ? "np. anna" : "np. anna lub DOMENA\\konto";
            dialog.PrimaryButtonText = createMode ? "Utwórz użytkownika" : "Dodaj";
        }

        modeButtons.SelectionChanged += (_, _) => SyncModeUi();
        SyncModeUi();

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                if (roleBox.SelectedItem is AccessLevelOption selectedRole)
                {
                    ViewModel.ComposerAccessOption = selectedRole;
                }

                var saved = modeButtons.SelectedIndex == 1
                    ? await ViewModel.CreateLocalUserAsync(userBox.Text, passwordBox.Password, confirmBox.Password)
                    : await ViewModel.AddExistingAsync(userBox.Text);

                if (!saved)
                {
                    args.Cancel = true;
                }
                else
                {
                    ClearSecrets(passwordBox, confirmBox);
                }
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            ClearSecrets(passwordBox, confirmBox);
        }
    }

    private async void SaveRole_Click(object sender, RoutedEventArgs e)
        => await ViewModel.ApplySelectedAccessLevelAsync();

    private async void RetryGrant_Click(object sender, RoutedEventArgs e)
        => await ViewModel.RetryGrantRdpAsync();

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedUser is not { } user)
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
        if (ViewModel.SelectedUser is not { CanManagePassword: true } user)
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
            ClearSecrets(passwordBox, confirmationBox);
            return;
        }

        await ViewModel.SetPasswordAsync(user, passwordBox.Password, confirmationBox.Password);
        ClearSecrets(passwordBox, confirmationBox);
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

    private static void ClearSecrets(params PasswordBox[] boxes)
    {
        foreach (var box in boxes)
        {
            box.Password = string.Empty;
        }
    }
}
