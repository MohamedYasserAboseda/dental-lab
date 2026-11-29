using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class ResetDataWindow : DialogWindowBase
{
    public ResetDataWindow(ResetDataViewModel viewModel) : base(viewModel) => InitializeComponent();
}
