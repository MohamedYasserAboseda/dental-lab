using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class StockEntryWindow : DialogWindowBase
{
    public StockEntryWindow(StockEntryViewModel viewModel) : base(viewModel) => InitializeComponent();
}
