using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalLab.Shared;

namespace DentalLab.Desktop.ViewModels;

/// <summary>Type-the-word confirmation before wiping all operational data from Settings.</summary>
public sealed partial class ResetDataViewModel : DialogViewModelBase
{
    public ResetDataViewModel()
    {
        ExpectedWord = Loc.Language == AppLanguage.Arabic ? "مسح" : "DELETE";
        Hint = string.Format(Loc["Reset_Hint"], ExpectedWord);
    }

    public override string Title => Loc["Reset_Title"];
    public string ExpectedWord { get; }
    public string Hint { get; }

    [ObservableProperty] private string _confirmation = string.Empty;
    public bool CanConfirm => string.Equals(Confirmation.Trim(), ExpectedWord, StringComparison.Ordinal);

    partial void OnConfirmationChanged(string value) => OnPropertyChanged(nameof(CanConfirm));

    [RelayCommand] private void Confirm() { if (CanConfirm) RequestClose(true); }
    [RelayCommand] private void Cancel() => RequestClose(false);
}
