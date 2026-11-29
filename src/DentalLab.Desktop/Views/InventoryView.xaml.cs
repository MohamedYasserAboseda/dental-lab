using System.Windows.Controls;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class InventoryView : UserControl
{
    private bool _initialized;

    public InventoryView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_initialized || DataContext is not InventoryViewModel vm) return;
            _initialized = true;
            await vm.InitializeAsync();
        };
    }
}
