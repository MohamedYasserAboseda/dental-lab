using DentalLab.Desktop.ViewModels;

namespace DentalLab.Desktop.Views;

public partial class ExpenseEditorWindow : DialogWindowBase
{
    public ExpenseEditorWindow(ExpenseEditorViewModel viewModel) : base(viewModel) => InitializeComponent();
}
