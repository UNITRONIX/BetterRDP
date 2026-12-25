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
        if (!ViewModel.CanMutateUsers)
        {
            return;
        }

        ViewModel.PrepareComposer();

        var userBox = new TextBox
        {
            Header = L.Get("users.field.account"),
            PlaceholderText = L.Get("users.composer.exampleany")
        };
        var passwordBox = new PasswordBox
        {
            Header = L.Get("users.field.password"),
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = L.Get("users.composer.password")
        };
        var confirmBox = new PasswordBox
        {
            Header = L.Get("users.field.confirm"),
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = L.Get("users.field.confirm")
        };
        var roleBox = new ComboBox
        {
            Header = L.Get("users.field.access"),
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
        modeButtons.Items.Add(L.Get("users.composer.existing"));
        modeButtons.Items.Add(L.Get("users.composer.createlocal"));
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
            Title = L.Get("users.page.add"),
            Content = panel,
            PrimaryButtonText = L.Get("users.composer.add"),
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        void SyncModeUi()
        {
            ViewModel.AddModeIndex = modeButtons.SelectedIndex;
            var createMode = modeButtons.SelectedIndex == 1;
            createFields.Visibility = createMode ? Visibility.Visible : Visibility.Collapsed;
            userBox.PlaceholderText = createMode
                ? L.Get("users.composer.examplelocal")
                : L.Get("users.composer.exampleany");
            dialog.PrimaryButtonText = createMode
                ? L.Get("users.composer.create")
                : L.Get("users.composer.add");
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
        => await ViewModel.SaveChangesAsync();

    private async void RetryGrant_Click(object sender, RoutedEventArgs e)
        => await ViewModel.RetryGrantRdpAsync();

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedUser is not { } user)
        {
            return;
        }

        var confirmed = await ConfirmAsync(
            L.Get("users.remove.title"),
            L.Format("users.remove.body", ("account", user.AccountName)));
        if (confirmed)
        {
            await ViewModel.RemoveAsync(user);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedUser is not { } user)
        {
            return;
        }

        var confirmed = await ConfirmAsync(
            L.Get("users.delete.title"),
            L.Format("users.delete.body", ("account", user.AccountName)));
        if (confirmed)
        {
            await ViewModel.DeleteAsync(user);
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
            Header = L.Get("users.field.newpassword"),
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = L.Get("users.field.newpassword")
        };
        var confirmationBox = new PasswordBox
        {
            Header = L.Get("users.field.confirm"),
            PasswordRevealMode = PasswordRevealMode.Hidden,
            PlaceholderText = L.Get("users.field.confirm")
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(passwordBox);
        panel.Children.Add(confirmationBox);

        var dialog = new ContentDialog
        {
            Title = L.Format("users.password.title", ("account", user.AccountName)),
            Content = panel,
            PrimaryButtonText = L.Get("users.password.change"),
            CloseButtonText = L.Get("common.cancel"),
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
            PrimaryButtonText = L.Get("common.continue"),
            CloseButtonText = L.Get("common.cancel"),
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
