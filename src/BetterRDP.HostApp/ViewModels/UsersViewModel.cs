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
    private bool isEmpty = true;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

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

    public async Task AddAsync(string userName)
    {
        try
        {
            await _directory.AddMemberAsync(userName, CancellationToken.None);
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(UsersViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
    }
}
