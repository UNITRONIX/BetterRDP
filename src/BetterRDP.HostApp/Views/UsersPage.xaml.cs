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

    private async void UserBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await AddAsync();
        }
    }

    private async Task AddAsync()
    {
        await ViewModel.AddAsync(UserBox.Text);
        if (!ViewModel.HasError)
        {
            UserBox.Text = "";
        }
    }
}
