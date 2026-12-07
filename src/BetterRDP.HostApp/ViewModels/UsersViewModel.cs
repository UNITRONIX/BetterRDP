using System.Collections.ObjectModel;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class UsersViewModel : ObservableObject
{
    private readonly IRdpUserDirectory _directory;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;
    private readonly List<RdpUser> _allUsers = [];

    private string? _pendingGrantAccount;
    private RdpAccessLevel _pendingGrantAccessLevel = RdpAccessLevel.User;

    public UsersViewModel(IRdpUserDirectory directory, IAppLog log, IOperatorSession operatorSession)
    {
        _directory = directory;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) => NotifySelectionCommands();
    }

    public ObservableCollection<RdpUser> Users { get; } = [];

    public IReadOnlyList<AccessLevelOption> AccessLevels { get; } = AccessLevelOption.All;

    [ObservableProperty]
    private string groupName = "Pulpit zdalny";

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private RdpUser? selectedUser;

    [ObservableProperty]
    private AccessLevelOption selectedAccessOption = AccessLevelOption.From(RdpAccessLevel.User);

    [ObservableProperty]
    private bool draftEnabled = true;

    [ObservableProperty]
    private bool draftPasswordNeverExpires;

    [ObservableProperty]
    private bool canManage = true;

    [ObservableProperty]
    private int addModeIndex;

    [ObservableProperty]
    private AccessLevelOption composerAccessOption = AccessLevelOption.From(RdpAccessLevel.User);

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? successMessage;

    [ObservableProperty]
    private bool isEmpty = true;

    [ObservableProperty]
    private bool hasNoSearchResults;

    [ObservableProperty]
    private bool isBusy;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasSuccess => !string.IsNullOrEmpty(SuccessMessage);

    public bool IsNotBusy => !IsBusy;

    public bool IsExistingMode => AddModeIndex == 0;

    public bool IsCreateMode => AddModeIndex == 1;

    public bool HasSelection => SelectedUser is not null;

    public bool HasNoSelection => SelectedUser is null;

    public bool NeedsElevation => !CanManage;

    public bool NeedsOperator => CanManage && !_operator.IsOperator;

    /// <summary>Elevated process and Operator mode — required for add/edit/remove.</summary>
    public bool CanMutateUsers => CanManage && _operator.IsOperator && IsNotBusy;

    public bool IsListVisible => !IsEmpty;

    public bool CanEditSelection => CanMutateUsers && HasSelection;

    public bool CanChangeSelectedAccessLevel
        => CanEditSelection && SelectedUser is { CanChangeAccessLevel: true };

    public bool CanManageSelectedPassword
        => CanEditSelection && SelectedUser is { CanManagePassword: true };

    public bool HasPendingGrantRetry
        => CanMutateUsers && !string.IsNullOrEmpty(_pendingGrantAccount);

    public bool IsDomainSelection
        => SelectedUser is { IsLocal: false };

    public bool CanEditLocalState
        => CanEditSelection && SelectedUser is { IsLocal: true, IsStatusKnown: true };

    public bool HasPendingChanges
    {
        get
        {
            if (SelectedUser is null || !SelectedUser.IsLocal || !SelectedUser.IsStatusKnown)
            {
                return false;
            }

            return SelectedAccessOption.Level != SelectedUser.AccessLevel
                || DraftEnabled != SelectedUser.IsEnabled
                || DraftPasswordNeverExpires != SelectedUser.PasswordNeverExpires;
        }
    }

    public bool CanSaveChanges => CanEditLocalState && HasPendingChanges;

    public string PendingGrantRetryLabel
        => string.IsNullOrEmpty(_pendingGrantAccount)
            ? string.Empty
            : $"Ponów dodanie {_pendingGrantAccount} do grupy RDP";

    public string EmptyListMessage
        => HasNoSearchResults
            ? "Brak kont pasujących do wyszukiwania."
            : "Nikt poza administratorami nie jest w grupie uprawnionej do Pulpitu zdalnego.";

    public string ComposerRoleDescription => ComposerAccessOption.Description;

    public string SelectedRoleDescription
        => SelectedUser is null ? string.Empty : SelectedAccessOption.Description;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnSuccessMessageChanged(string? value) => OnPropertyChanged(nameof(HasSuccess));

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotBusy));
        NotifySelectionCommands();
    }

    partial void OnCanManageChanged(bool value)
    {
        OnPropertyChanged(nameof(NeedsElevation));
        OnPropertyChanged(nameof(NeedsOperator));
        NotifySelectionCommands();
    }

    partial void OnAddModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsExistingMode));
        OnPropertyChanged(nameof(IsCreateMode));
    }

    partial void OnComposerAccessOptionChanged(AccessLevelOption value)
        => OnPropertyChanged(nameof(ComposerRoleDescription));

    partial void OnSelectedAccessOptionChanged(AccessLevelOption value)
    {
        OnPropertyChanged(nameof(SelectedRoleDescription));
        NotifySelectionCommands();
    }

    partial void OnDraftEnabledChanged(bool value) => NotifySelectionCommands();

    partial void OnDraftPasswordNeverExpiresChanged(bool value) => NotifySelectionCommands();

    partial void OnSelectedUserChanged(RdpUser? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasNoSelection));
        OnPropertyChanged(nameof(SelectedRoleDescription));
        OnPropertyChanged(nameof(IsDomainSelection));
        OnPropertyChanged(nameof(CanEditLocalState));
        if (value is not null)
        {
            SelectedAccessOption = AccessLevelOption.From(value.AccessLevel);
            DraftEnabled = value.IsEnabled;
            DraftPasswordNeverExpires = value.PasswordNeverExpires;
        }

        NotifySelectionCommands();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter(preserveSelection: true);

    public async Task RefreshAsync(string? selectAccountName = null)
    {
        try
        {
            CanManage = await _directory.CanManageAsync(CancellationToken.None);
            GroupName = await _directory.GetGroupNameAsync(CancellationToken.None);
            var members = await _directory.GetMembersAsync(CancellationToken.None);
            _allUsers.Clear();
            _allUsers.AddRange(members);
            ErrorMessage = null;
            ApplyFilter(preserveSelection: false, selectAccountName);
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void PrepareComposer()
    {
        AddModeIndex = 0;
        ComposerAccessOption = AccessLevelOption.From(RdpAccessLevel.User);
        ClearMessages();
    }

    /// <summary>Adds an existing account after checking it exists and is not a member yet.</summary>
    public async Task<bool> AddExistingAsync(string userName)
    {
        IsBusy = true;
        ClearMessages();
        try
        {
            if (!CanManage || !_operator.IsOperator)
            {
                ShowError("Odblokuj tryb operatora, aby zarządzać kontami.");
                return false;
            }

            var account = (userName ?? string.Empty).Trim();
            if (account.Length == 0)
            {
                ShowError("Podaj nazwę konta.");
                return false;
            }

            var lookup = await _directory.LookupAccountAsync(account, CancellationToken.None);
            switch (lookup)
            {
                case RdpAccountLookup.NotFound:
                    ShowError(account.Contains('\\') || account.Contains('@')
                        ? $"Nie znaleziono konta {account}. Sprawdź DOMENA\\konto (lub UPN), join domeny i łączność z DC."
                        : $"Nie znaleziono konta {account} na tym komputerze. Utwórz je w trybie „Utwórz nowe konto lokalne”.");
                    return false;
                case RdpAccountLookup.Member:
                    ShowError($"{account} jest już w grupie {GroupName}.");
                    return false;
            }

            await _directory.AddMemberAsync(account, CancellationToken.None);
            _operator.NoteActivity();

            var isDomainAccount = RdpAccountName.LooksLikeForeignDomain(account);
            if (!isDomainAccount && ComposerAccessOption.Level == RdpAccessLevel.Administrator)
            {
                await _directory.SetAccessLevelAsync(account, RdpAccessLevel.Administrator, CancellationToken.None);
            }

            ClearPendingGrant();
            ShowSuccess(isDomainAccount
                ? $"Dodano {account} do grupy {GroupName}. Hasło i role domenowe pozostają po stronie AD."
                : $"Dodano {account} do grupy {GroupName}.");
            await RefreshAsync(account);
            return true;
        }
        catch (Exception exception)
        {
            ReportError(exception);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Creates a local account with a password and grants it Remote Desktop access.</summary>
    public async Task<bool> CreateLocalUserAsync(string userName, string password, string confirmation)
    {
        IsBusy = true;
        try
        {
            if (!CanManage || !_operator.IsOperator)
            {
                ShowError("Odblokuj tryb operatora, aby zarządzać kontami.");
                return false;
            }

            var account = (userName ?? string.Empty).Trim();
            if (account.Length == 0)
            {
                ShowError("Podaj nazwę nowego konta.");
                return false;
            }

            if (account.Contains('\\'))
            {
                ShowError("Nowe konto lokalne podaj bez nazwy domeny, np. anna.");
                return false;
            }

            if (string.IsNullOrEmpty(password))
            {
                ShowError("Podaj hasło dla nowego konta.");
                return false;
            }

            if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                ShowError("Hasła nie są identyczne.");
                return false;
            }

            var result = await _directory.CreateLocalUserAndGrantRdpAsync(
                account,
                password,
                ComposerAccessOption.Level,
                CancellationToken.None);

            if (!result.Succeeded)
            {
                SetPendingGrant(result.AccountName, ComposerAccessOption.Level);
                SuccessMessage = result.RdpGroupGranted
                    ? $"Utworzono konto {result.AccountName} i dodano do grupy {GroupName}."
                    : $"Utworzono konto {result.AccountName}.";
                ErrorMessage = result.ErrorMessage
                    ?? "Nadanie uprawnień nie powiodło się.";
                OnPropertyChanged(nameof(HasSuccess));
                OnPropertyChanged(nameof(HasError));
                NotifySelectionCommands();
                await RefreshAsync(result.AccountName);
                // Close the composer: account exists; retry grant from the page InfoBar.
                return result.AccountCreated;
            }

            ClearPendingGrant();
            ShowSuccess($"Utworzono konto {result.AccountName} ({ComposerAccessOption.Label}).");
            await RefreshAsync(result.AccountName);
            return true;
        }
        catch (Exception exception)
        {
            ReportError(exception);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Retries RDP (and optional admin) group grant after a partial create.</summary>
    public async Task RetryGrantRdpAsync()
    {
        if (string.IsNullOrEmpty(_pendingGrantAccount))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var account = _pendingGrantAccount;
            var level = _pendingGrantAccessLevel;
            await _directory.GrantRdpAccessAsync(account, level, CancellationToken.None);
            ClearPendingGrant();
            ShowSuccess($"Dodano {account} do grupy {GroupName}.");
            await RefreshAsync(account);
        }
        catch (Exception exception)
        {
            ReportError(exception, keepPendingGrant: true);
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
            await RefreshAsync(user.AccountName);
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

    public async Task ApplySelectedAccessLevelAsync() => await SaveChangesAsync();

    /// <summary>Persists local account role + enable + password-never-expires drafts.</summary>
    public async Task SaveChangesAsync()
    {
        if (SelectedUser is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            _operator.EnsureOperator();
            if (!SelectedUser.IsLocal || !SelectedUser.IsStatusKnown)
            {
                ShowError("Edycja stanu konta dotyczy tylko kont lokalnych.");
                return;
            }

            if (!HasPendingChanges)
            {
                ShowSuccess("Brak zmian do zapisania.");
                return;
            }

            var account = SelectedUser.AccountName;
            var roleChanged = SelectedAccessOption.Level != SelectedUser.AccessLevel;
            var stateChanged = DraftEnabled != SelectedUser.IsEnabled
                || DraftPasswordNeverExpires != SelectedUser.PasswordNeverExpires;

            if (stateChanged)
            {
                await _directory.SetLocalAccountStateAsync(
                    account,
                    DraftEnabled,
                    DraftPasswordNeverExpires,
                    CancellationToken.None);
            }

            if (roleChanged)
            {
                await _directory.SetAccessLevelAsync(
                    account,
                    SelectedAccessOption.Level,
                    CancellationToken.None);
            }

            _operator.NoteActivity();
            ShowSuccess($"Zapisano zmiany dla {SelectedUser.DisplayName}.");
            await RefreshAsync(account);
        }
        catch (Exception exception)
        {
            ReportError(exception);
            if (SelectedUser is not null)
            {
                SelectedAccessOption = AccessLevelOption.From(SelectedUser.AccessLevel);
                DraftEnabled = SelectedUser.IsEnabled;
                DraftPasswordNeverExpires = SelectedUser.PasswordNeverExpires;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter(bool preserveSelection, string? selectAccountName = null)
    {
        var preferred = selectAccountName
            ?? (preserveSelection ? SelectedUser?.AccountName : null);

        var filtered = RdpUserStatus.Filter(_allUsers, SearchText);
        Users.Clear();
        foreach (var user in filtered)
        {
            Users.Add(user);
        }

        HasNoSearchResults = _allUsers.Count > 0 && Users.Count == 0;
        IsEmpty = Users.Count == 0;
        OnPropertyChanged(nameof(EmptyListMessage));
        OnPropertyChanged(nameof(IsListVisible));

        if (preferred is not null)
        {
            SelectedUser = Users.FirstOrDefault(user =>
                string.Equals(user.AccountName, preferred, StringComparison.OrdinalIgnoreCase));
        }
        else if (SelectedUser is not null
                 && !Users.Any(user => string.Equals(user.AccountName, SelectedUser.AccountName, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedUser = null;
        }

        if (SelectedUser is null && Users.Count > 0 && string.IsNullOrWhiteSpace(SearchText))
        {
            SelectedUser = Users[0];
        }
    }

    private void NotifySelectionCommands()
    {
        OnPropertyChanged(nameof(CanMutateUsers));
        OnPropertyChanged(nameof(NeedsOperator));
        OnPropertyChanged(nameof(CanEditSelection));
        OnPropertyChanged(nameof(CanChangeSelectedAccessLevel));
        OnPropertyChanged(nameof(CanManageSelectedPassword));
        OnPropertyChanged(nameof(HasPendingGrantRetry));
        OnPropertyChanged(nameof(PendingGrantRetryLabel));
        OnPropertyChanged(nameof(IsDomainSelection));
        OnPropertyChanged(nameof(CanEditLocalState));
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(CanSaveChanges));
    }


    private void SetPendingGrant(string account, RdpAccessLevel level)
    {
        _pendingGrantAccount = account;
        _pendingGrantAccessLevel = level;
        NotifySelectionCommands();
    }

    private void ClearPendingGrant()
    {
        _pendingGrantAccount = null;
        _pendingGrantAccessLevel = RdpAccessLevel.User;
        NotifySelectionCommands();
    }

    private void ClearMessages()
    {
        ErrorMessage = null;
        SuccessMessage = null;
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

    private void ReportError(Exception exception, bool keepPendingGrant = false)
    {
        // Never log passwords: the directory builds messages without them.
        _log.Error(nameof(UsersViewModel), exception.Message, exception);
        if (!keepPendingGrant)
        {
            ClearPendingGrant();
        }

        SuccessMessage = null;
        ErrorMessage = exception.Message;
        NotifySelectionCommands();
    }
}
