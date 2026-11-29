using System.Windows.Controls;
using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class ExpensesView : UserControl
{
    private bool _initialized;

    public ExpensesView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_initialized || DataContext is not ExpensesViewModel vm) return;
            _initialized = true;
            await vm.InitializeAsync();
        };
    }
}
