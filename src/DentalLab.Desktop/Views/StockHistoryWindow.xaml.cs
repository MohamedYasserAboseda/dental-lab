using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class StockHistoryWindow : DialogWindowBase
{
    public StockHistoryWindow(StockHistoryViewModel viewModel) : base(viewModel) => InitializeComponent();
}
