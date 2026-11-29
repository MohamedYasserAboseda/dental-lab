using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class InventoryItemEditorWindow : DialogWindowBase
{
    public InventoryItemEditorWindow(InventoryItemEditorViewModel viewModel) : base(viewModel) => InitializeComponent();
}
