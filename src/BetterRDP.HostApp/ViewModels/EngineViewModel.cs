using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class EngineViewModel : ObservableObject
{
    private readonly ISessionHostEngine _engine;

    public EngineViewModel(ISessionHostEngine engine) => _engine = engine;

    [ObservableProperty]
    private string capability = "…";

    [ObservableProperty]
    private string message = "Sprawdzanie silnika…";

    [ObservableProperty]
    private string? errorMessage;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsReady { get; private set; }

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    public async Task RefreshAsync()
    {
        try
        {
            var status = await _engine.GetStatusAsync(CancellationToken.None);
            Capability = status.Capability switch
            {
                EngineCapability.Ready => "Gotowy",
                EngineCapability.NotInstalled => "Nie zainstalowany",
                _ => "Nieznany"
            };
            Message = status.Message;
            IsReady = status.Capability == EngineCapability.Ready;
            OnPropertyChanged(nameof(IsReady));
            ErrorMessage = null;
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
    }
}
