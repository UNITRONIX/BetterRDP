using System.Collections.ObjectModel;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class UsersViewModel : ObservableObject
{
    private readonly IRdpUserDirectory _directory;
    private readonly IAppLog _log;

    public UsersViewModel(IRdpUserDirectory directory, IAppLog log)
    {
        _directory = directory;
        _log = log;
    }

    public ObservableCollection<RdpUser> Users { get; } = [];

    [ObservableProperty]
    private string groupName = "Pulpit zdalny";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? successMessage;

    [ObservableProperty]
    private bool isEmpty = true;

    [ObservableProperty]
    private bool isBusy;

    /// <summary>0 = add an existing account, 1 = create a new local account.</summary>
    [ObservableProperty]
    private int addModeIndex;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasSuccess => !string.IsNullOrEmpty(SuccessMessage);

    public bool IsExistingMode => AddModeIndex == 0;

    public bool IsCreateMode => AddModeIndex == 1;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnSuccessMessageChanged(string? value) => OnPropertyChanged(nameof(HasSuccess));

    partial void OnAddModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsExistingMode));
        OnPropertyChanged(nameof(IsCreateMode));
    }

    public async Task RefreshAsync()
    {
        try
        {
            GroupName = await _directory.GetGroupNameAsync(CancellationToken.None);
            var members = await _directory.GetMembersAsync(CancellationToken.None);
            Users.Clear();
            foreach (var member in members)
            {
                Users.Add(member);
            }

            ErrorMessage = null;
            IsEmpty = Users.Count == 0;
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    /// <summary>Adds an existing account after checking it exists and is not a member yet.</summary>
    public async Task AddExistingAsync(string userName)
    {
        IsBusy = true;
        try
        {
            var account = (userName ?? string.Empty).Trim();
            if (account.Length == 0)
            {
                ShowError("Podaj nazwę konta.");
                return;
            }

            var lookup = await _directory.LookupAccountAsync(account, CancellationToken.None);
            switch (lookup)
            {
                case RdpAccountLookup.NotFound:
                    ShowError($"Nie znaleziono konta {account} na tym komputerze. Utwórz je w trybie „Utwórz nowe konto lokalne”.");
                    return;
                case RdpAccountLookup.Member:
                    ShowError($"{account} jest już w grupie {GroupName}.");
                    return;
            }

            await _directory.AddMemberAsync(account, CancellationToken.None);
            ShowSuccess($"Dodano {account} do grupy {GroupName}.");
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Creates a local account with a password and grants it Remote Desktop access.</summary>
    public async Task CreateLocalUserAsync(string userName, string password, string confirmation)
    {
        IsBusy = true;
        try
        {
            var account = (userName ?? string.Empty).Trim();
            if (account.Length == 0)
            {
                ShowError("Podaj nazwę nowego konta.");
                return;
            }

            if (account.Contains('\\'))
            {
                ShowError("Nowe konto lokalne podaj bez nazwy domeny, np. anna.");
                return;
            }

            if (string.IsNullOrEmpty(password))
            {
                ShowError("Podaj hasło dla nowego konta.");
                return;
            }

            if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                ShowError("Hasła nie są identyczne.");
                return;
            }

            await _directory.CreateLocalUserAndGrantRdpAsync(account, password, CancellationToken.None);
            ShowSuccess($"Utworzono konto {account} i dodano je do grupy {GroupName}.");
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Removes the account from the RDP group. The Windows account stays.</summary>
    public async Task RemoveAsync(RdpUser user)
    {
        IsBusy = true;
        try
        {
            await _directory.RemoveMemberAsync(user.AccountName, CancellationToken.None);
            ShowSuccess($"Usunięto {user.AccountName} z grupy {GroupName}. Konto w systemie zostało.");
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Sets a new password for a local account.</summary>
    public async Task SetPasswordAsync(RdpUser user, string password, string confirmation)
    {
        IsBusy = true;
        try
        {
            if (!user.CanManagePassword)
            {
                ShowError("Hasło można zmienić tylko dla konta lokalnego tego komputera.");
                return;
            }

            if (string.IsNullOrEmpty(password))
            {
                ShowError("Podaj nowe hasło.");
                return;
            }

            if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                ShowError("Hasła nie są identyczne.");
                return;
            }

            await _directory.SetLocalPasswordAsync(user.AccountName, password, CancellationToken.None);
            ShowSuccess($"Zmieniono hasło konta {user.AccountName}.");
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowError(string message)
    {
        SuccessMessage = null;
        ErrorMessage = message;
    }

    private void ShowSuccess(string message)
    {
        ErrorMessage = null;
        SuccessMessage = message;
    }

    private void ReportError(Exception exception)
    {
        // Never log passwords: the directory builds messages without them.
        _log.Error(nameof(UsersViewModel), exception.Message, exception);
        SuccessMessage = null;
        ErrorMessage = exception.Message;
    }
}
