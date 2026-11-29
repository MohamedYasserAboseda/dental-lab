using System.Windows;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class ConfirmDialogWindow : DialogWindowBase
{
    public ConfirmDialogWindow(ConfirmDialogViewModel viewModel) : base(viewModel)
    {
        InitializeComponent();
        if (viewModel.IsDanger) ConfirmButton.Style = (Style)FindResource("DangerButton");
    }
}
