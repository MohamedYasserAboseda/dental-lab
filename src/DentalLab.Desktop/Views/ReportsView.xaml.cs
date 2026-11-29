using System.Windows.Controls;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class ReportsView : UserControl
{
    private bool _initialized;

    public ReportsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_initialized || DataContext is not ReportsViewModel vm) return;
            _initialized = true;
            await vm.InitializeAsync();
        };
    }
}
