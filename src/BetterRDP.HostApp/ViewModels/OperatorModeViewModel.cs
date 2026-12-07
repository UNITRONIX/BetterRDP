using BetterRDP.Core;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterRDP.HostApp.ViewModels;

public partial class OperatorModeViewModel : ObservableObject
{
    private readonly IOperatorSession _operator;
    private readonly IAppLog _log;

    public OperatorModeViewModel(IOperatorSession operatorSession, IAppLog log)
    {
        _operator = operatorSession;
        _log = log;
        _operator.ModeChanged += (_, _) => RefreshFromSession();
        RefreshFromSession();
    }

    [ObservableProperty]
    private bool isOperator;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string? statusMessage;

    public bool IsViewer => !IsOperator;

    public bool IsNotBusy => !IsBusy;

    public string ModeLabel => IsOperator ? "Operator" : "Podgląd";

    public string ModeHint => IsOperator
        ? "Mutacje odblokowane. Blokada po 10 min bezczynności."
        : "Tryb podglądu — zmiany wymagają trybu operatora.";

    public string ToggleLabel => IsOperator ? "Zablokuj" : "Odblokuj operatora…";

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool CanOfferElevatedFallback => _operator.CanUnlockBecauseProcessIsElevated;

    partial void OnIsOperatorChanged(bool value)
    {
        OnPropertyChanged(nameof(IsViewer));
        OnPropertyChanged(nameof(ModeLabel));
        OnPropertyChanged(nameof(ModeHint));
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
                StatusMessage = "Przywrócono tryb podglądu.";
                return;
            }

            try
            {
                var unlocked = await _operator.TryUnlockAsync();
                StatusMessage = unlocked
                    ? "Tryb operatora odblokowany."
                    : "Nie odblokowano trybu operatora.";
            }
            catch (HostOperationException exception) when (ShouldOfferElevatedFallback(exception.Message))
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
                    StatusMessage = "Anulowano odblokowanie trybu operatora.";
                    return;
                }

                _operator.UnlockElevatedSession();
                StatusMessage = "Tryb operatora odblokowany (proces już działa jako administrator).";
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

    private static bool ShouldOfferElevatedFallback(string message)
        => message.Contains("1909", StringComparison.Ordinal)
           || message.Contains("musi zostać zmienione", StringComparison.OrdinalIgnoreCase)
           || message.Contains("Hasło konta wygasło", StringComparison.OrdinalIgnoreCase);
}
