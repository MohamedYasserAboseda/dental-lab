using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class SupplierEditorWindow : DialogWindowBase
{
    public SupplierEditorWindow(SupplierEditorViewModel viewModel) : base(viewModel) => InitializeComponent();
}
