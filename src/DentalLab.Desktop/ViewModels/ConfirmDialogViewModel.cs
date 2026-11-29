using CommunityToolkit.Mvvm.Input;

namespace DentalLab.Desktop.ViewModels;

/// <summary>Themed yes/no dialog used for destructive or hard-to-undo actions.</summary>
public sealed partial class ConfirmDialogViewModel : DialogViewModelBase
{
    private readonly string _title;

    public ConfirmDialogViewModel(string title, string message, string? confirmText = null, bool danger = false)
    {
        _title = title;
        Message = message;
        ConfirmText = string.IsNullOrWhiteSpace(confirmText) ? Loc["Invoice_Confirm"] : confirmText;
        IsDanger = danger;
    }

    public override string Title => _title;
    public string Message { get; }
    public string ConfirmText { get; }

    /// <summary>True turns the confirm button red (deletion, restore, ...).</summary>
    public bool IsDanger { get; }

    [RelayCommand] private void Confirm() => RequestClose(true);
    [RelayCommand] private void Cancel() => RequestClose(false);
}
