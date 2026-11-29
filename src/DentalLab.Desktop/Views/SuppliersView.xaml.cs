using System.Windows.Controls;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class SuppliersView : UserControl
{
    private bool _initialized;

    public SuppliersView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_initialized || DataContext is not SuppliersViewModel vm) return;
            _initialized = true;
            await vm.InitializeAsync();
        };
    }
}
