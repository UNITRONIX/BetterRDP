using BetterRDP.Core;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace BetterRDP.HostApp.ViewModels;

public partial class OperatorModeViewModel : ObservableObject
{
    private readonly IOperatorSession _operator;
    private readonly IAppLog _log;
    private readonly DispatcherQueue? _uiQueue;

    public OperatorModeViewModel(IOperatorSession operatorSession, IAppLog log)
    {
        _operator = operatorSession;
        _log = log;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        _operator.ModeChanged += (_, _) => Dispatch(RefreshFromSession);
        L.Current.LanguageChanged += (_, _) => Dispatch(NotifyLanguage);
        RefreshFromSession();
    }

    private void Dispatch(Action action)
    {
        if (_uiQueue is null || _uiQueue.HasThreadAccess)
        {
            action();
            return;
        }

        _uiQueue.TryEnqueue(() => action());
    }

    [ObservableProperty]
    private bool isOperator;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string? statusMessage;

    public bool IsViewer => !IsOperator;

    public bool IsNotBusy => !IsBusy;

    public string ModeLabel => IsOperator ? L.Get("operator.mode.operator") : L.Get("operator.mode.viewer");

    public string ModeHint => L.Get("operator.hint");

    /// <summary>Shown only in operator mode — Window x:Bind cannot use StaticResource converters.</summary>
    public Visibility ModeHintVisibility => IsOperator ? Visibility.Visible : Visibility.Collapsed;

    public string ToggleLabel => IsOperator ? L.Get("operator.toggle.lock") : L.Get("operator.toggle.unlock");

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool CanOfferElevatedFallback => _operator.CanUnlockBecauseProcessIsElevated;

    partial void OnIsOperatorChanged(bool value)
    {
        OnPropertyChanged(nameof(IsViewer));
        OnPropertyChanged(nameof(ModeLabel));
        OnPropertyChanged(nameof(ModeHint));
        OnPropertyChanged(nameof(ModeHintVisibility));
        OnPropertyChanged(nameof(ToggleLabel));
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));

    partial void OnStatusMessageChanged(string? value) => OnPropertyChanged(nameof(HasStatusMessage));

    /// <summary>
    /// Optional UI hook: when CredUI fails with password-must-change (1909), the shell may
    /// ask the user to confirm elevated fallback unlock.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmElevatedFallbackAsync { get; set; }

    [RelayCommand]
    public async Task ToggleAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = null;
        try
        {
            if (IsOperator)
            {
                _operator.Lock();
                StatusMessage = L.Get("operator.locked");
                return;
            }

            try
            {
                var unlocked = await _operator.TryUnlockAsync();
                StatusMessage = unlocked
                    ? L.Get("operator.unlocked")
                    : L.Get("operator.unlockfailed");
            }
            catch (HostOperationException exception) when (ShouldOfferElevatedFallback(exception))
            {
                _log.Warning(nameof(OperatorModeViewModel), exception.Message);
                if (ConfirmElevatedFallbackAsync is null || !CanOfferElevatedFallback)
                {
                    StatusMessage = exception.Message;
                    return;
                }

                var accepted = await ConfirmElevatedFallbackAsync(exception.Message);
                if (!accepted)
                {
                    StatusMessage = L.Get("operator.cancelled");
                    return;
                }

                _operator.UnlockElevatedSession();
                StatusMessage = L.Get("operator.elevated");
            }
        }
        catch (Exception exception) when (exception is HostOperationException or InvalidOperationException)
        {
            _log.Warning(nameof(OperatorModeViewModel), exception.Message);
            StatusMessage = exception.Message;
        }
        catch (Exception exception)
        {
            _log.Error(nameof(OperatorModeViewModel), exception.Message, exception);
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
            RefreshFromSession();
        }
    }

    public void NoteActivity() => _operator.NoteActivity();

    private void RefreshFromSession()
    {
        IsOperator = _operator.IsOperator;
        OnPropertyChanged(nameof(CanOfferElevatedFallback));
    }

    private void NotifyLanguage()
    {
        OnPropertyChanged(nameof(ModeLabel));
        OnPropertyChanged(nameof(ModeHint));
        OnPropertyChanged(nameof(ToggleLabel));
    }

    private static bool ShouldOfferElevatedFallback(HostOperationException exception)
        => exception.Code is HostErrorCodes.PasswordMustChange or HostErrorCodes.PasswordExpired
           || exception.Message.Contains("1909", StringComparison.Ordinal);
}
